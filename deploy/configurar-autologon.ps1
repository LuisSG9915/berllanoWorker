<#
.SYNOPSIS
  Configura el inicio de sesion automatico de Windows para un usuario.

.DESCRIPTION
  El worker (lector de huellas) y el checador corren en la sesion del usuario;
  sin sesion iniciada no hay checador despues de un reinicio. Esto deja la PC
  entrando sola con el usuario indicado.

  - Valida la contrasena antes de guardarla (evita bloquear el arranque).
  - La contrasena se guarda como secreto LSA (cifrada), igual que Sysinternals
    Autologon; NO queda en texto plano en el registro.
  - Desactiva "requerir Windows Hello" (impide el autologon en Windows 10/11).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\configurar-autologon.ps1 -Usuario "SUC1-CAJA1\caja"
  powershell -ExecutionPolicy Bypass -File .\configurar-autologon.ps1 -Quitar
#>
[CmdletBinding()]
param(
    [string]$Usuario = "$env:USERDOMAIN\$env:USERNAME",
    [System.Security.SecureString]$Password,
    [switch]$Quitar
)
$ErrorActionPreference = 'Stop'

$esAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $esAdmin) { Write-Error "Ejecuta este script como Administrador."; exit 1 }

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class LsaSecreto
{
    [StructLayout(LayoutKind.Sequential)]
    struct LSA_UNICODE_STRING { public ushort Length; public ushort MaximumLength; public IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)]
    struct LSA_OBJECT_ATTRIBUTES { public int Length; public IntPtr RootDirectory; public IntPtr ObjectName; public uint Attributes; public IntPtr SecurityDescriptor; public IntPtr SecurityQualityOfService; }

    [DllImport("advapi32.dll")] static extern uint LsaOpenPolicy(IntPtr systemName, ref LSA_OBJECT_ATTRIBUTES attrs, uint access, out IntPtr handle);
    [DllImport("advapi32.dll")] static extern uint LsaStorePrivateData(IntPtr handle, ref LSA_UNICODE_STRING key, IntPtr data);
    [DllImport("advapi32.dll")] static extern uint LsaStorePrivateData(IntPtr handle, ref LSA_UNICODE_STRING key, ref LSA_UNICODE_STRING data);
    [DllImport("advapi32.dll")] static extern uint LsaClose(IntPtr handle);
    [DllImport("advapi32.dll")] static extern int LsaNtStatusToWinError(uint status);

    static LSA_UNICODE_STRING Cadena(string s)
    {
        return new LSA_UNICODE_STRING {
            Buffer = Marshal.StringToHGlobalUni(s),
            Length = (ushort)(s.Length * 2),
            MaximumLength = (ushort)((s.Length + 1) * 2) };
    }

    // valor null = borrar el secreto
    public static void Guardar(string nombre, string valor)
    {
        var attrs = new LSA_OBJECT_ATTRIBUTES();
        IntPtr pol;
        uint st = LsaOpenPolicy(IntPtr.Zero, ref attrs, 0x00000020 /*POLICY_CREATE_SECRET*/, out pol);
        if (st != 0) throw new System.ComponentModel.Win32Exception(LsaNtStatusToWinError(st));
        var clave = Cadena(nombre);
        try
        {
            if (valor == null) st = LsaStorePrivateData(pol, ref clave, IntPtr.Zero);
            else
            {
                var dato = Cadena(valor);
                try { st = LsaStorePrivateData(pol, ref clave, ref dato); }
                finally { Marshal.FreeHGlobal(dato.Buffer); }
            }
            if (st != 0 && !(valor == null && st == 0xC0000034 /*no existia*/))
                throw new System.ComponentModel.Win32Exception(LsaNtStatusToWinError(st));
        }
        finally { Marshal.FreeHGlobal(clave.Buffer); LsaClose(pol); }
    }
}
'@

$winlogon = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon'

if ($Quitar) {
    Set-ItemProperty $winlogon -Name AutoAdminLogon -Value '0'
    Remove-ItemProperty $winlogon -Name DefaultPassword -ErrorAction SilentlyContinue
    [LsaSecreto]::Guardar('DefaultPassword', $null)
    Write-Host "Inicio de sesion automatico desactivado." -ForegroundColor Green
    exit 0
}

$partes = $Usuario.Split('\')
$dominio = if ($partes.Count -gt 1) { $partes[0] } else { $env:COMPUTERNAME }
$nombre  = $partes[-1]

if (-not $Password) { $Password = Read-Host "Contrasena de Windows de $dominio\$nombre" -AsSecureString }
$plano = [Runtime.InteropServices.Marshal]::PtrToStringUni([Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($Password))

# Validar antes de guardar: una contrasena mala dejaria la PC atorada al arrancar.
Add-Type -AssemblyName System.DirectoryServices.AccountManagement
$tipo = if ($dominio -ieq $env:COMPUTERNAME) { 'Machine' } else { 'Domain' }
$ctx = New-Object System.DirectoryServices.AccountManagement.PrincipalContext($tipo, $(if ($tipo -eq 'Domain') { $dominio } else { $env:COMPUTERNAME }))
if (-not $ctx.ValidateCredentials($nombre, $plano)) {
    Write-Error "La contrasena de $dominio\$nombre no es correcta. No se configuro el inicio automatico."
    exit 1
}

Set-ItemProperty $winlogon -Name AutoAdminLogon    -Value '1'
Set-ItemProperty $winlogon -Name DefaultUserName   -Value $nombre
Set-ItemProperty $winlogon -Name DefaultDomainName -Value $dominio
Remove-ItemProperty $winlogon -Name DefaultPassword -ErrorAction SilentlyContinue   # nada en texto plano
Remove-ItemProperty $winlogon -Name AutoLogonCount  -ErrorAction SilentlyContinue   # sin limite de veces
[LsaSecreto]::Guardar('DefaultPassword', $plano)
$plano = $null

# Windows 10/11: "Solo permitir Windows Hello" bloquea el autologon.
$pl = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device'
if (Test-Path $pl) { Set-ItemProperty $pl -Name DevicePasswordLessBuildVersion -Value 0 -Type DWord }

Write-Host "Inicio de sesion automatico: $dominio\$nombre" -ForegroundColor Green
