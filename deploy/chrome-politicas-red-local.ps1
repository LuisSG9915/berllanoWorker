# Politicas de Chrome para que las PWA (servidas por http desde IIS publico)
# puedan llamar al berllanoWorker en la LAN de la caja (http://<ip-lan>:5000).
#
# Ejecutar en CADA PC de caja, en PowerShell como Administrador:
#   powershell -ExecutionPolicy Bypass -File .\chrome-politicas-red-local.ps1
# Despues cerrar Chrome por completo (taskkill /IM chrome.exe /F) y revisar
# chrome://policy (las 3 politicas deben decir "Correcto").
#
# Para quitarlas:  .\chrome-politicas-red-local.ps1 -Quitar

param([switch]$Quitar)

$origenes = @(
    'http://217.216.95.62:8078',   # Berllano
    'http://217.216.95.62:9094',   # Ferandi
    'http://217.216.95.62:9030'    # Leiko
)

$politicas = @(
    'LocalNetworkAccessAllowedForUrls',              # permiso de red local
    'InsecurePrivateNetworkRequestsAllowedForUrls',  # red local desde origen http
    'OverrideSecurityRestrictionsOnInsecureOrigin'   # tratar el origen http como seguro
)

$navegadores = @(
    'HKLM:\SOFTWARE\Policies\Google\Chrome',
    'HKLM:\SOFTWARE\Policies\Microsoft\Edge'
)

$esAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
           ).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $esAdmin) { Write-Error 'Ejecuta este script como Administrador.'; exit 1 }

foreach ($base in $navegadores) {
    foreach ($p in $politicas) {
        $ruta = Join-Path $base $p
        if (Test-Path $ruta) { Remove-Item $ruta -Recurse -Force }
        if ($Quitar) { continue }

        New-Item -Path $ruta -Force | Out-Null
        $i = 1
        foreach ($o in $origenes) {
            Set-ItemProperty -Path $ruta -Name "$i" -Value $o
            $i++
        }
    }
}

if ($Quitar) {
    Write-Host 'Politicas eliminadas. Reinicia Chrome/Edge.'
} else {
    foreach ($base in $navegadores) {
        Write-Host "`n== $base"
        foreach ($p in $politicas) {
            $v = (Get-ItemProperty (Join-Path $base $p)).PSObject.Properties |
                 Where-Object { $_.Name -match '^\d+$' } | ForEach-Object { $_.Value }
            Write-Host ("  {0}: {1}" -f $p, ($v -join ', '))
        }
    }
    Write-Host "`nListo. Cierra Chrome/Edge por completo (taskkill /IM chrome.exe /F) y revisa chrome://policy."
}
