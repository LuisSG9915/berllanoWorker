# berllanoWorker — Guía de instalación y uso

El **berllanoWorker** es un programa pequeño que se instala en **cada PC de
caja**. La PWA (el punto de venta en el navegador) le habla por HTTP en
`http://<ip-de-la-caja>:5000` para usar el hardware que el navegador no puede
tocar directamente:

| Hardware | Qué hace | Rutas |
|---|---|---|
| Impresora de tickets / documentos | Imprime tickets ESC/POS y PDFs | `/api/impresion/*` |
| Terminal Banorte (pinpad) | Cobros, cashback, cancelaciones | `/api/terminal/*` |
| Lector de huellas DigitalPersona | Enrolar, verificar, identificar | `/api/biometria/*` |
| (Diagnóstico) | Saber si el worker está vivo | `/api/sistema/*` |

```text
 Navegador (PWA en IIS)                         PC de caja
 http://217.216.95.62:8078/pos  ──HTTP──►  berllanoWorker :5000
                                                 ├─► impresora de Windows
                                                 ├─► BanorteWorker.exe ─► pinpad ─► Payworks
                                                 ├─► lector de huellas USB
                                                 └─► SQL Server (cberp) para leer la configuración
```

> 📘 Para el detalle fino de la terminal Banorte (respuestas reales, campos de
> cada endpoint, códigos de error) consulta
> [README-TERMINAL.md](README-TERMINAL.md).

---

## Índice

0. [Dónde están los archivos (empieza aquí)](#0-dónde-están-los-archivos-empieza-aquí)
1. [Requisitos de la PC de caja](#1-requisitos-de-la-pc-de-caja)
2. [Instalación paso a paso](#2-instalación-paso-a-paso)
3. [Configurar `cat_RecursosWorker` (impresoras, pinpad y lector por caja)](#3-configurar-cat_recursosworker)
4. [Peticiones con ejemplos](#4-peticiones-con-ejemplos)
5. [Actualizar el worker a una versión nueva](#5-actualizar-el-worker-a-una-versión-nueva)
6. [Solución de problemas](#6-solución-de-problemas)
7. [Referencia rápida](#7-referencia-rápida)

---

## 0. Dónde están los archivos (empieza aquí)

Todo lo necesario para instalar vive dentro de este proyecto:

```text
berllanoWorker\
├── README.md                     ← esta guía
├── README-TERMINAL.md            ← referencia detallada de la terminal Banorte
├── appsettings.json              ← configuración base (se copia al instalar)
├── publish\                      ← binarios compilados (se generan en el paso 2.2)
├── tools\SumatraPDF.exe          ← imprime PDFs (se copia al instalar)
└── deploy\                       ← SCRIPTS DE INSTALACIÓN
    ├── install-worker.ps1                    (PowerShell) instala el worker como servicio
    ├── install-worker-session.ps1            (PowerShell) modo sesión, SOLO si hay lector de huellas
    ├── chrome-politicas-red-local.ps1        (PowerShell) permite a Chrome/Edge hablar con el worker
    ├── test-terminal.ps1                     (PowerShell) pruebas de humo
    ├── alta-terminal-banorte.sql             (SQL) alta de una caja: terminal + recursos  ← el principal
    ├── alta-recursos.sql                     (SQL) crea la tabla cat_RecursosWorker y sus SPs (una sola vez por BD)
    ├── cat_RecursosWorker_suc97_caja1.sql    (SQL) ejemplo ya armado: sucursal 97, caja 1
    ├── sp_ticket_banorte.fix-null-20261127.sql   (SQL) corrige el SP del voucher Banorte
    └── sp_ticket_banorte.backup-20261127.sql     (SQL) respaldo del SP original
```

Ruta completa en el servidor de desarrollo:
`C:\desarrollo\cb\berllano\berllanoWorker\deploy\`

**Orden en que se usan:**

| # | Script | Dónde se ejecuta | Cuándo |
|---|---|---|---|
| 1 | `alta-recursos.sql` | SSMS, en la BD del ERP | Solo si la tabla `cat_RecursosWorker` aún no existe en esa BD |
| 2 | `sp_ticket_banorte.fix-null-20261127.sql` | SSMS, en la BD del ERP | Una vez por BD (corrige el voucher) |
| 3 | `install-worker.ps1` | PowerShell **Administrador**, en la PC de caja | Al instalar |
| 4 | `alta-terminal-banorte.sql` | SSMS, en la BD del ERP | Una vez por caja |
| 5 | `chrome-politicas-red-local.ps1` | PowerShell **Administrador**, en la PC de caja | Una vez por PC |
| 6 | `install-worker-session.ps1` | PowerShell **Administrador**, en la PC de caja | Solo si la caja tiene lector de huellas |
| 7 | `test-terminal.ps1` | PowerShell, en la PC de caja | Para validar al final |

---

## 1. Requisitos de la PC de caja

- **Windows 10/11 o Server**, con usuario administrador para instalar.
- **Red**: la PC y la pinpad en la misma LAN. Anota la IP de la PC
  (`ipconfig`) y la IP de la pinpad.
- **Acceso a SQL Server** `217.216.95.62,1475` (el worker lee ahí su
  configuración).
- **Impresora de tickets instalada en Windows**. Anota su nombre **exacto**
  como aparece en *Panel de control → Dispositivos e impresoras*
  (ej. `generic`, `EPSON TM-T20`).
- **Archivos de Banorte** (los entrega soporte, no vienen en este repo):

  ```text
  C:\asesor\BanortePOS\
      BanorteWorker.exe            ← obligatorio para cobrar
      Pinpad.tpv / Pinpad.dll      ← librería nativa de la pinpad
      BanortePayworksWrapper.dll   ← solo si se harán devoluciones
      Logs\                        ← la crea el instalador
  ```

- **Lector de huellas** (opcional): instalar el *U.are.U SDK* de
  DigitalPersona antes de usar `/api/biometria`.
- **No hace falta instalar .NET**: el publish es *self-contained*.

---

## 2. Instalación paso a paso

### 2.1 Prepara la base de datos (una vez por BD)

Abre SSMS conectado a `217.216.95.62,1475` y elige la BD del ERP que usará la
caja (`cberp`, `cberpFerandi`, `CBERPLEIKO`…).

1. Si la tabla `cat_RecursosWorker` no existe, ejecuta
   `deploy\alta-recursos.sql` (crea la tabla y los SP
   `sp_cat_RecursosWorker_Obtener / _Guardar / _Eliminar`).
2. Ejecuta `deploy\sp_ticket_banorte.fix-null-20261127.sql`. Corrige el SP
   que arma el voucher: la versión vieja truena con *"Data is Null"* o con
   *"Invalid length parameter passed to the LEFT or SUBSTRING function"*
   cuando el pago no trae cashback.

> ⚠️ El worker y la API deben apuntar a **la misma BD**. Si la API usa
> `cberp` y el worker `cberpFerandi`, la PWA verá cajas que el worker no
> encuentra.

### 2.2 Compila (publish)

En la PC de desarrollo (o donde tengas el código):

```powershell
cd C:\desarrollo\cb\berllano\berllanoWorker
dotnet publish -c Release -r win-x86 --self-contained -o publish
```

Deja la carpeta `publish\` lista para copiar. **Debe ser x86** (la librería
de la pinpad es de 32 bits).

### 2.3 Instala el servicio

En la PC de caja, PowerShell **como Administrador**:

```powershell
cd C:\desarrollo\cb\berllano\berllanoWorker
Stop-Service berllanoWorker -Force -ErrorAction SilentlyContinue   # si ya existía
.\deploy\install-worker.ps1 -WorkerKey "<LLAVE_DEL_WORKER>"
```

Parámetros útiles:

| Parámetro | Default | Para qué |
|---|---|---|
| `-WorkerKey` | **obligatorio** | Llave que la PWA manda en `X-Worker-Key`. Debe ser **igual** a `VITE_WORKER_KEY` del `.env` de la PWA |
| `-PublishDir` | `..\publish` | Carpeta con los binarios |
| `-InstallDir` | `C:\berllanoWorker` | Dónde se instala |
| `-Puerto` | `5000` | Puerto HTTP |
| `-NewComputerName` | — | Renombra la PC (ej. `SUC97-CAJA1`, máx. 15 caracteres; requiere reinicio) |

Lo que hace el script, en orden:

1. Copia `publish\` a `C:\berllanoWorker` (incluye `SumatraPDF.exe`).
2. Crea `C:\asesor\BanortePOS\Logs`.
3. Escribe `WorkerKey` y `Puerto` en `C:\berllanoWorker\appsettings.json`.
4. Pone la red en perfil **Privada**.
5. Abre el firewall: TCP 5000 solo para la subred local.
6. Registra e inicia el servicio `berllanoWorker` (arranque automático).
7. Verifica que responda `/api/sistema/identidad`.

### 2.4 Configura `C:\berllanoWorker\appsettings.json`

> ⚠️ El instalador copia el `appsettings.json` **del repo** y solo cambia
> llave y puerto. **Siempre revisa** la BD y la sucursal después de instalar.

Abre `C:\berllanoWorker\appsettings.json` y ajusta estas secciones:

```jsonc
{
  "Worker": {
    "Puerto": 5000,
    "WorkerKey": "<LLAVE_DEL_WORKER>"          // la puso el instalador
  },
  "ConnectionStrings": {
    // BD del ERP de ESTA caja (cberp / cberpFerandi / CBERPLEIKO)
    "cberp": "Server=217.216.95.62,1475;Database=<BD_ERP>;User Id=<usr>;Password=<pwd>;TrustServerCertificate=True;Encrypt=False;Connection Timeout=5;"
  },
  "CajaLocal": {
    "IdEmpresaDefault": 1,                     // cia / IdEmpresa
    "SucursalDefault": 97,                     // sucursal de ESTA PC
    "CajaDefault": 1,                          // caja de ESTA PC
    "CacheMinutos": 5,
    "RutaCacheJson": "C:\\berllanoWorker\\data\\config_cajas_cache.json"
  },
  "Impresion": {
    "CodePage": 858,                           // 850/858 según la miniprinter
    "Columnas": 40                             // ancho del ticket (40/42)
  },
  "TerminalBanorte": {
    "IpTerminal": "192.168.100.81",            // IP de la pinpad (respaldo)
    "PuertoDefault": "1818",                   // siempre 1818
    "ModoDefault": "AUT",                      // AUT = pruebas sin cargo | PRD = real
    "Usuario": "<usuario_payworks>",           // respaldo si la caja no está en t_banorte_usuarios
    "Password": "<password_payworks>",
    "Afiliacion": "<afiliacion>"
  }
}
```

Reinicia para aplicar cambios:

```powershell
Restart-Service berllanoWorker
```

### 2.5 Da de alta la caja en la BD

En SSMS, en la BD del ERP, abre `deploy\alta-terminal-banorte.sql`, **ajusta
las variables del inicio** y ejecútalo:

```sql
DECLARE @sucursal   INT           = 97;                  -- debe existir en Cat_sucursales
DECLARE @caja       INT           = 1;
DECLARE @usr        NVARCHAR(100) = N'<usuario_payworks>';
DECLARE @pass       NVARCHAR(100) = N'<password_payworks>';
DECLARE @afiliacion NVARCHAR(100) = N'<afiliacion>';
DECLARE @modo       VARCHAR(10)   = 'AUT';               -- AUT pruebas / PRD producción
DECLARE @equipo     NVARCHAR(60)  = N'PC-SUC97-C1';      -- etiqueta única de la caja
DECLARE @ipWorker   NVARCHAR(50)  = N'192.168.100.54';   -- IP de la PC de caja
DECLARE @hostWorker NVARCHAR(120) = N'win-81avr1hmbne.local';
DECLARE @impresora  NVARCHAR(150) = N'generic';          -- nombre EXACTO en Windows
DECLARE @ipPinpad   NVARCHAR(150) = N'192.168.100.81';   -- IP de la pinpad
```

Da de alta dos cosas (y se puede volver a ejecutar sin duplicar):

- `t_banorte_usuarios` → credenciales Payworks de la pinpad.
- `cat_RecursosWorker` → impresora `Tickets`, impresora `Documentos` e IP
  de la pinpad (`TerminalBanorte`). Ver la [sección 3](#3-configurar-cat_recursosworker).

### 2.6 Permite que el navegador hable con el worker

La PWA se sirve desde un IIS público (`http://217.216.95.62:...`) y el worker
vive en la LAN (`http://192.168.x.x:5000`). Chrome y Edge **bloquean** eso por
defecto. En DevTools se ve como **"CORS error"** y en la PWA como
*"Resultado del cargo desconocido"*.

En cada PC de caja, PowerShell **como Administrador**:

```powershell
powershell -ExecutionPolicy Bypass -File C:\desarrollo\cb\berllano\berllanoWorker\deploy\chrome-politicas-red-local.ps1
taskkill /IM chrome.exe /F
taskkill /IM msedge.exe /F
```

Habilita estos sitios en Chrome y Edge:

| Sitio | Origen |
|---|---|
| Berllano | `http://217.216.95.62:8078` |
| Ferandi | `http://217.216.95.62:9094` |
| Leiko | `http://217.216.95.62:9099` |

Comprueba en `chrome://policy` (o `edge://policy`) que estas tres directivas
digan **Correcto**:

- `LocalNetworkAccessAllowedForUrls`
- `InsecurePrivateNetworkRequestsAllowedForUrls`
- `OverrideSecurityRestrictionsOnInsecureOrigin`

Para agregar otro sitio, edita la lista `$origenes` del script y vuelve a
ejecutarlo. Para quitarlas: `...\chrome-politicas-red-local.ps1 -Quitar`.

### 2.7 Configura la PWA

En el `.env` de la PWA (antes de compilarla para IIS):

```ini
VITE_WORKER_KEY=<LLAVE_DEL_WORKER>     # la MISMA que -WorkerKey del paso 2.3
```

Si las llaves no coinciden, todo responde **401** (*"Sin autorización"*).

En la PWA, abre el modal de **selección de equipo/caja** y elige el `Equipo`
que diste de alta en el paso 2.5.

### 2.8 Verifica

En la PC de caja:

```powershell
$K = "<LLAVE_DEL_WORKER>"

# 1) ¿Está vivo? (no pide llave)
curl.exe http://localhost:5000/api/sistema/identidad

# 2) ¿Ve la configuración de su caja?
curl.exe "http://localhost:5000/api/sistema/cajas?sucursal=97" -H "X-Worker-Key: $K"

# 3) ¿Imprime? (ticket de prueba en la impresora 'Tickets' de la caja)
curl.exe "http://localhost:5000/api/impresion/prueba?recurso=Tickets&sucursal=97&caja=1" -H "X-Worker-Key: $K"

# 4) ¿La pinpad está en línea?
curl.exe "http://localhost:5000/api/terminal/terminales?sucursal=97&verificarPing=true" -H "X-Worker-Key: $K"
```

Pruebas completas con el script:

```powershell
.\deploy\test-terminal.ps1 -WorkerKey $K -Sucursal 97 -Caja 1                    # sin tocar la pinpad
.\deploy\test-terminal.ps1 -WorkerKey $K -Sucursal 97 -Caja 1 -IncluirLlaves     # + carga de llaves
.\deploy\test-terminal.ps1 -WorkerKey $K -Sucursal 97 -Caja 1 -IncluirCobro -MontoPrueba 1.00   # cobro real (revisa AUT/PRD)
```

El código de salida del script es el número de fallas (0 = todo bien).

### 2.9 Solo si la caja tiene lector de huellas: modo sesión

El lector DigitalPersona **no funciona cuando el worker corre como servicio**
(responde `503` al instante). Hay que correrlo dentro de la sesión del
usuario:

```powershell
.\deploy\install-worker-session.ps1      # como Administrador
```

Deshabilita el servicio y crea una tarea programada que arranca el worker
oculto al iniciar sesión. La PC necesita **sesión iniciada** (autologon)
para que el worker funcione.

```powershell
Start-ScheduledTask berllanoWorker          # arrancar
Stop-Process -Name berllanoWorker -Force    # detener
Get-ScheduledTask berllanoWorker            # estado
```

---

## 3. Configurar `cat_RecursosWorker`

Esta tabla le dice a la **PWA** a qué PC mandar cada operación, y al
**worker** qué impresora o pinpad usar en cada caja. Sin filas para una
caja, la PWA no la ofrece y el worker responde *"La Caja X de la Sucursal Y
no tiene una impresora asignada…"*.

### 3.1 Qué significa cada columna

| Columna | Quién la usa | Qué poner |
|---|---|---|
| `IdEmpresa` | ambos | `1` (cia) |
| `IdSucursal` | ambos | sucursal (debe existir en `Cat_sucursales`) |
| `Caja` | worker | número de caja lógica (`1`, `2`…) |
| `Recurso` | ambos | tipo de recurso (ver 3.2) |
| `Equipo` | PWA | etiqueta del **slot de caja** que se ve en el modal de selección. No es el hostname. Única por sucursal y recurso |
| `IpWorker` | PWA | IP LAN de la PC donde corre el worker (`192.168.100.54`) |
| `HostWorker` | PWA | nombre mDNS de respaldo (`<hostname>.local`) |
| `Puerto` | PWA | `5000` |
| `NombreDispositivoLocal` | worker | depende del recurso (ver 3.2) |
| `Activo` | ambos | `1` = se usa, `0` = ignorado |

### 3.2 Recursos que existen

| `Recurso` | `NombreDispositivoLocal` | Obligatorio |
|---|---|---|
| `Tickets` | nombre **exacto** de la impresora de tickets en Windows (`generic`) | Sí (ventas y voucher) |
| `Documentos` | impresora para PDFs (`Microsoft Print to PDF`, láser…) | Si se imprimen documentos |
| `TerminalBanorte` | **IP de la pinpad** (`192.168.100.81`) | Si la caja cobra con tarjeta |
| `LectorHuella` | informativo (`U.are.U Fingerprint Reader`) | Si la caja usa huella |

Se necesita **una fila por recurso** y por caja.

### 3.3 Ejemplo: una caja

Sucursal 97, caja 1, PC `192.168.100.54`, impresora `generic`, pinpad `192.168.100.81`:

| IdSucursal | Caja | Equipo | Recurso | IpWorker | NombreDispositivoLocal |
|---|---|---|---|---|---|
| 97 | 1 | PC-SUC97-C1 | Tickets | 192.168.100.54 | generic |
| 97 | 1 | PC-SUC97-C1 | Documentos | 192.168.100.54 | Microsoft Print to PDF |
| 97 | 1 | PC-SUC97-C1 | TerminalBanorte | 192.168.100.54 | 192.168.100.81 |

**Forma recomendada:** `deploy\alta-terminal-banorte.sql` (paso 2.5).
**Una fila suelta:** usa el SP, que inserta o actualiza:

```sql
EXEC dbo.sp_cat_RecursosWorker_Guardar
     @IdEmpresa = 1, @IdSucursal = 97, @Caja = 1,
     @Equipo = 'PC-SUC97-C1', @Recurso = 'Tickets',
     @IpWorker = '192.168.100.54', @HostWorker = 'win-81avr1hmbne.local',
     @Puerto = 5000, @NombreDispositivoLocal = 'generic', @Activo = 1;
```

**Consultar** lo que tiene una sucursal:

```sql
EXEC dbo.sp_cat_RecursosWorker_Obtener @IdEmpresa = 1, @IdSucursal = 97;
```

**Quitar** un recurso:

```sql
EXEC dbo.sp_cat_RecursosWorker_Eliminar @IdEmpresa = 1, @IdSucursal = 97, @Caja = 1, @Recurso = 'Documentos';
```

### 3.4 Ejemplo: dos cajas en la misma PC

Una PC puede atender varias cajas. Cada caja lleva **su propio `Equipo`**
pero la **misma `IpWorker`**:

| Caja | Equipo | Recurso | IpWorker | NombreDispositivoLocal |
|---|---|---|---|---|
| 1 | PC-SUC97-C1 | Tickets | 192.168.100.54 | prueba |
| 1 | PC-SUC97-C1 | TerminalBanorte | 192.168.100.54 | 192.168.100.81 |
| 2 | PC-SUC97-C2 | Tickets | 192.168.100.54 | generic |
| 2 | PC-SUC97-C2 | TerminalBanorte | 192.168.100.54 | 192.168.100.81 |

- La PWA elige el `Equipo` y manda la `caja` en cada petición; el worker
  imprime en la impresora de esa caja.
- Si comparten pinpad (misma IP), los cobros se hacen uno a la vez; el
  segundo espera o recibe `423`.
- **No repitas `Equipo`** entre cajas: en `cberp` hay índices únicos por
  `(IdEmpresa, IdSucursal, Equipo, Recurso)` y por
  `(IdEmpresa, IdSucursal, Caja, Recurso)`. Si lo repites, falla con
  *"Cannot insert duplicate key… IX_cat_RecursosWorker_Unico"*.

### 3.5 Comprobar desde el worker

```powershell
curl.exe "http://localhost:5000/api/sistema/cajas?sucursal=97" -H "X-Worker-Key: $K"
```

```json
[{"caja":1,
  "impresoras":[
    {"recurso":"Tickets","nombreDispositivoLocal":"generic","instaladaLocal":true},
    {"recurso":"Documentos","nombreDispositivoLocal":"Microsoft Print to PDF","instaladaLocal":true}],
  "terminal":{"cia":1,"sucursal":97,"caja":1,"idTerminal":"PENDIENTE","puerto":"1818",
              "afiliacion":"8626674","usuario":"a8626674","modo":"AUT","origen":"DB"},
  "ipPinpad":"192.168.100.81"}]
```

- `[]` vacío → la sucursal no tiene filas en esa BD (revisa la BD del
  `appsettings.json`).
- `instaladaLocal:false` → el nombre no coincide con ninguna impresora de
  Windows de esa PC.
- `ipPinpad:null` → falta el recurso `TerminalBanorte`.
- Siempre manda `?sucursal=N`: sin él, la respuesta mezcla todas las sucursales.

> Los cambios en la tabla tardan hasta **5 minutos** en verse (caché). Para
> aplicarlos ya: `Restart-Service berllanoWorker`.

---

## 4. Peticiones con ejemplos

**Reglas generales:**

- Base: `http://<ip-de-la-caja>:5000`. En la misma PC: `http://localhost:5000`.
- Todas las rutas `/api/*` **excepto** `/api/sistema/*` piden el header
  `X-Worker-Key: <LLAVE_DEL_WORKER>`. Sin él → `401`.
- La caja se elige con `sucursal` y `caja` en el body (o headers
  `X-Sucursal` / `X-Caja`). Si no se mandan, se usan `SucursalDefault` /
  `CajaDefault` del `appsettings.json`.
- Los ejemplos están en PowerShell. Usa `curl.exe` (no `curl`, que en
  PowerShell es otro comando):

```powershell
$B = "http://localhost:5000"
$K = "<LLAVE_DEL_WORKER>"
```

### 4.1 Sistema (diagnóstico)

**¿Está vivo?** — `GET /api/sistema/identidad` (sin llave)

```powershell
curl.exe "$B/api/sistema/identidad"
```

```json
{"hostname":"WIN-81AVR1HMBNE","hostMdns":"win-81avr1hmbne.local",
 "ipsLan":["192.168.100.54"],"puerto":5000,"version":"1.0.0+737b217…",
 "status":"ONLINE","cajaDefault":1,"sucursalDefault":97}
```

**Configuración por caja** — `GET /api/sistema/cajas?sucursal=97`
(ver ejemplo de respuesta en la [sección 3.5](#35-comprobar-desde-el-worker)).

### 4.2 Impresión

**Impresoras instaladas en esta PC** — `GET /api/impresion/impresoras`

```powershell
curl.exe "$B/api/impresion/impresoras" -H "X-Worker-Key: $K"
```

**Ticket de prueba** — `GET /api/impresion/prueba`

```powershell
curl.exe "$B/api/impresion/prueba?recurso=Tickets&sucursal=97&caja=1" -H "X-Worker-Key: $K"
```

```json
{"status":200,"mensaje":"Ticket de prueba enviado a 'Tickets'"}
```

**Imprimir un ticket** — `POST /api/impresion/ticket`

```powershell
$body = @'
{
  "sucursal": 97,
  "caja": 1,
  "recurso": "Tickets",
  "ticket_dataset": [
    { "consecutivo": 1, "modo": "CENTRADO_GRANDE_NEGRITA", "data": "BERLLANO" },
    { "consecutivo": 2, "modo": "CENTRADO_NORMAL",         "data": "Sucursal 97 - Caja 1" },
    { "consecutivo": 3, "modo": "TEXTO_PLANO",             "data": "----------------------------------------" },
    { "consecutivo": 4, "modo": "TEXTO_PLANO",             "data": "1 x Producto de prueba          $10.00" },
    { "consecutivo": 5, "modo": "DERECHA_NEGRITA",         "data": "TOTAL $10.00" },
    { "consecutivo": 6, "modo": "AVANCE",                  "data": "" },
    { "consecutivo": 7, "modo": "CORTE_PAPEL",             "data": "" }
  ]
}
'@
$body | curl.exe -X POST "$B/api/impresion/ticket" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

```json
{"status":200,"mensaje":"Ticket enviado a cola de impresion"}
```

- `consecutivo` define el orden (acepta decimales: `1`, `1.5`, `2`…).
- `modo`: ver la [tabla de modos](#72-modos-de-línea-del-ticket).
- `recurso`: vacío o `"Tickets"` → usa la impresora de `cat_RecursosWorker`.
  Si pones el **nombre real** de una impresora de Windows
  (`"Microsoft Print to PDF"`), imprime directo sin consultar la BD.

**Imprimir un PDF** — `POST /api/impresion/documento`

```powershell
$body = '{"sucursal":97,"caja":1,"recurso":"Documentos","url_file":"https://servidor/archivo.pdf"}'
$body | curl.exe -X POST "$B/api/impresion/documento" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

El worker descarga el PDF (máx. 50 MB, 15 s) y lo manda con SumatraPDF.

### 4.3 Terminal Banorte

> En modo `AUT` **no hay cargo real**. En `PRD` sí. Revisa el modo con
> `GET /api/terminal/terminales` antes de probar.

**Terminales configuradas y si responden** — `GET /api/terminal/terminales`

```powershell
curl.exe "$B/api/terminal/terminales?sucursal=97&verificarPing=true" -H "X-Worker-Key: $K"
```

```json
[{"sucursal":97,"caja":1,"ipTerminal":"192.168.100.81","puerto":"1818",
  "afiliacion":"8626674","usuario":"a8626674","modo":"AUT","online":true}]
```

**Cargar llaves** (primera vez o si la pinpad lo pide) — `POST /api/terminal/llaves`

```powershell
'{"sucursal":97,"caja":1}' | curl.exe -X POST "$B/api/terminal/llaves" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

```json
{"aprobada":true,"estado":"A","codigoRespuesta":"00","mensajeRespuesta":"Llave obtenida", "...": "..."}
```

**Cobro** (la pinpad pide la tarjeta ~30 s) — `POST /api/terminal/cobro`

Es la llamada que hace la PWA. Con `no_venta` cobra, registra el pago en el
ERP y saca el voucher por la impresora `Tickets`.

```powershell
$body = @'
{
  "monto": 10.00,
  "referencia": "TC1-V30",
  "no_venta": 30,
  "usuario_pos": "ADMIN",
  "corte": 0,
  "corte_parcial": 0,
  "sucursal": 97,
  "caja": 1,
  "monto_retiro": 0,
  "efectivo": 0,
  "pago_combinado": "",
  "imprimir_voucher": true
}
'@
$body | curl.exe -X POST "$B/api/terminal/cobro" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

```json
{"aprobada":true,"estado":"A","codigoRespuesta":"00",
 "mensajeRespuesta":"Aprobada por Payworks modo prueba",
 "ventaInsertada":true,"mensajeInsercion":"Pago registrado en cberp (Secuencia: 1)",
 "ticketImpreso":true,"mensajeTicket":"Voucher enviado a impresora"}
```

| Campo | Para qué |
|---|---|
| `monto` | importe a cobrar (obligatorio, $0.01 – $999,999.99) |
| `no_venta` | folio de la venta; si es `> 0` registra el pago y saca el voucher |
| `monto_retiro` | `> 0` → cashback: la pinpad entrega ese efectivo |
| `imprimir_voucher` | `true` = imprime el voucher en `Tickets` |
| `referencia` | texto libre que regresa en la respuesta |

- `ventaInsertada:false` → el cargo **sí pasó** pero no se guardó en BD:
  revisa `mensajeInsercion` y **no vuelvas a cobrar**.
- `ticketImpreso:false` → el cargo pasó; revisa `mensajeTicket`
  (ver [solución de problemas](#6-solución-de-problemas)).

**Retiro de efectivo** — `POST /api/terminal/retiro`

```powershell
'{"monto":500.00,"monto_venta":0,"sucursal":97,"caja":1}' | curl.exe -X POST "$B/api/terminal/retiro" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

`monto` = efectivo a entregar; `monto_venta` = cargo a la venta (0 = igual a `monto`).

**Cancelar lo que la pinpad esté esperando** — `POST /api/terminal/cancelacion`

```powershell
'{"transaccion_id":"RESET","sucursal":97,"caja":1}' | curl.exe -X POST "$B/api/terminal/cancelacion" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

**Devolución real** (referencia Payworks de 12 dígitos + monto):

```powershell
'{"transaccion_id":"821809432189","monto":10.00,"no_venta":30,"sucursal":97,"caja":1}' | curl.exe -X POST "$B/api/terminal/cancelacion" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

La referencia está en `detalle_ventas_pagos.ref_financiera`. Requiere
`BanortePayworksWrapper.dll`.

**Verificar una transacción** — `POST /api/terminal/verificar`

```powershell
'{"numero_control":"27125954B","sucursal":97,"caja":1}' | curl.exe -X POST "$B/api/terminal/verificar" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"
```

El `numero_control` lo genera el worker; está en
`detalle_ventas_pagos.codigo_transaccion`.

### 4.4 Biometría (lector de huellas)

Requiere el modo sesión ([paso 2.9](#29-solo-si-la-caja-tiene-lector-de-huellas-modo-sesión)).

```powershell
# Enrolar: el empleado pone el dedo 4 veces -> regresa la plantilla en Base64
'{"empleado":"0003"}' | curl.exe -X POST "$B/api/biometria/huella" -H "X-Worker-Key: $K" -H "Content-Type: application/json" --data-binary "@-"

# Verificar 1:1 -> "1" coincide | "0" no coincide
curl.exe -X POST "$B/api/biometria/verificar/0003" -H "X-Worker-Key: $K"

# Identificar 1:N -> {"claveEmpleado":"0003"}
curl.exe -X POST "$B/api/biometria/identificar" -H "X-Worker-Key: $K"

# Recargar huellas desde la BD
curl.exe -X POST "$B/api/biometria/recargar-cache" -H "X-Worker-Key: $K"
```

`408` = nadie puso el dedo en 15 s. `503` = lector desconectado o worker
corriendo como servicio.

---

## 5. Actualizar el worker a una versión nueva

No hace falta reinstalar. Solo hay que reemplazar los binarios **sin pisar**
la configuración:

```powershell
# 1) Compilar
cd C:\desarrollo\cb\berllano\berllanoWorker
dotnet publish -c Release -r win-x86 --self-contained -o publish

# 2) Detener, copiar (sin appsettings.json) y arrancar   — como Administrador
Stop-Service berllanoWorker -Force
robocopy .\publish C:\berllanoWorker /E /XF appsettings.json
Start-Service berllanoWorker

# 3) Verificar
curl.exe http://localhost:5000/api/sistema/identidad
```

El campo `version` de la respuesta incluye el commit compilado.

En modo sesión (lector de huellas): cambia `Stop-Service` por
`Stop-Process -Name berllanoWorker -Force` y `Start-Service` por
`Start-ScheduledTask berllanoWorker`.

---

## 6. Solución de problemas

**Dónde mirar primero:** el log del día en
`C:\berllanoWorker\logs\worker-AAAAMMDD.log`. Cada petición que **llega** al
worker aparece ahí. Si una petición no aparece, el problema está antes:
navegador, red o firewall.

| Síntoma | Causa | Solución |
|---|---|---|
| PWA: *"Resultado del cargo desconocido"* y DevTools: **CORS error**; la petición no aparece en el log | Chrome/Edge bloquean el acceso de la página pública a la red local | [Paso 2.6](#26-permite-que-el-navegador-hable-con-el-worker): `chrome-politicas-red-local.ps1` y reiniciar el navegador |
| `401` / *"Sin autorización"* | `VITE_WORKER_KEY` de la PWA ≠ `Worker:WorkerKey` del worker | Igualar las llaves y `Restart-Service berllanoWorker` |
| *"La Caja X de la Sucursal Y no tiene una impresora asignada para el recurso 'Tickets'"* | Falta la fila `Tickets` en `cat_RecursosWorker` de **la BD del worker** | [Sección 3](#3-configurar-cat_recursosworker) |
| *"…no tiene terminal configurada en t_banorte_usuarios"* | La caja no está en `t_banorte_usuarios` ni es la caja default de la PC | `alta-terminal-banorte.sql` |
| `ticketImpreso:false` con *"Data is Null"* o *"Invalid length parameter passed to the LEFT or SUBSTRING function"* | `sp_ticket_banorte` viejo en esa BD | Ejecutar `sp_ticket_banorte.fix-null-20261127.sql` en esa BD |
| `503` *"La terminal … no respondió al chequeo TCP"* | Pinpad apagada, IP mal o en otra red | Revisar la IP en el recurso `TerminalBanorte` |
| `423` | La pinpad o la impresora ya está ocupada con otra operación | Esperar a que termine |
| `408` en cobro | El cliente no pasó la tarjeta a tiempo | Reintentar |
| Cambié la tabla y el worker sigue usando lo viejo | Caché de 5 min | `Restart-Service berllanoWorker` |
| `/api/sistema/cajas?sucursal=N` regresa `[]` | El worker apunta a otra BD o la sucursal no tiene filas | Revisar `ConnectionStrings:cberp` y `SucursalDefault` |
| Tras reinstalar, el worker apunta a otra BD o sucursal | El instalador copia el `appsettings.json` del repo | Revisar el [paso 2.4](#24-configura-cberllanoworkerappsettingsjson) |
| Lector de huellas: `503` inmediato | El worker corre como servicio | [Paso 2.9](#29-solo-si-la-caja-tiene-lector-de-huellas-modo-sesión) |

**Comandos útiles:**

```powershell
Get-Service berllanoWorker                                   # estado
Restart-Service berllanoWorker                               # reiniciar
Get-Content C:\berllanoWorker\logs\worker-$(Get-Date -f yyyyMMdd).log -Tail 50 -Wait   # log en vivo
Get-NetTCPConnection -LocalPort 5000 -State Listen           # ¿escucha el puerto?
Test-NetConnection 192.168.100.81 -Port 1818                 # ¿responde la pinpad?
```

---

## 7. Referencia rápida

### 7.1 Códigos HTTP

| Código | Significado |
|---|---|
| `200` | OK (o `aprobada:true`) |
| `400` | La pinpad respondió pero no aprobó (declinada, cancelada, no existe) |
| `401` | Falta `X-Worker-Key` o es incorrecta |
| `408` | Tiempo agotado esperando tarjeta o huella |
| `422` | Datos inválidos o caja sin configuración |
| `423` | Dispositivo ocupado |
| `503` | Dispositivo apagado, desconectado o sin archivos de Banorte |

### 7.2 Modos de línea del ticket

| `modo` | Efecto |
|---|---|
| `TEXTO_PLANO` | texto normal a la izquierda (default) |
| `NEGRITA` | negrita a la izquierda |
| `GRANDE_NEGRITA` | doble tamaño + negrita |
| `CENTRADO` / `CENTRADO_NORMAL` | centrado |
| `CENTRADO_NEGRITA` | centrado + negrita |
| `CENTRADO_GRANDE_NEGRITA` | centrado, doble tamaño + negrita (títulos) |
| `DERECHA` | alineado a la derecha |
| `DERECHA_NEGRITA` | derecha + negrita (totales) |
| `AVANCE` | salto de líneas |
| `CORTE_PAPEL` | corte total |
| `CORTE_PARCIAL` | corte parcial |
| `CAJON` / `ABRE_CAJON` / `ABRIR_CAJON` | abre el cajón de dinero |

### 7.3 Rutas y archivos en la PC de caja

| Qué | Dónde |
|---|---|
| Instalación | `C:\berllanoWorker\` |
| Configuración | `C:\berllanoWorker\appsettings.json` |
| Logs del worker | `C:\berllanoWorker\logs\` |
| Caché de configuración | `C:\berllanoWorker\data\` |
| Archivos Banorte | `C:\asesor\BanortePOS\` |
| Logs de Banorte | `C:\asesor\BanortePOS\Logs\` |
| Servicio de Windows | `berllanoWorker` |
| Puerto | `5000` (TCP, solo subred local) |
