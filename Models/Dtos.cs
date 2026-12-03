using System.Text.Json.Serialization;

namespace berllanoWorker.Models;

// Contrato del docx: { "recurso": "Miniprinter_Caja1", "ticket_dataset": [ { consecutivo, modo, data } ] }
public class TicketLineaDto
{
    // decimal (no int) para aceptar consecutivos fraccionarios tipo "0.5", "13.543"
    // que usa el formato de tickets heredado; el ordenamiento sigue siendo numerico.
    [JsonPropertyName("consecutivo")]
    public decimal Consecutivo { get; set; }

    [JsonPropertyName("modo")]
    public string Modo { get; set; } = "TEXTO_PLANO";

    [JsonPropertyName("data")]
    public string Data { get; set; } = string.Empty;
}

public class TicketRequestDto
{
    // Nombre fisico de impresora Windows O alias de recurso en
    // cat_RecursosWorker ("Tickets", "Documentos", custom). Vacio -> "Tickets".
    [JsonPropertyName("recurso")]
    public string Recurso { get; set; } = string.Empty;

    [JsonPropertyName("sucursal")]
    public int? Sucursal { get; set; }

    [JsonPropertyName("caja")]
    public int? Caja { get; set; }

    [JsonPropertyName("forzar_recarga")]
    public bool ForzarRecarga { get; set; } = false;

    [JsonPropertyName("ticket_dataset")]
    public List<TicketLineaDto> TicketDataset { get; set; } = new();
}

// Contrato del docx: { "url_file": "https://empresa.com/doc.pdf", "recurso": "HP_LaserJet_Oficina" }
public class DocumentoRequestDto
{
    [JsonPropertyName("url_file")]
    public string UrlFile { get; set; } = string.Empty;

    // Igual que ticket: nombre fisico o alias. Vacio -> "Documentos".
    [JsonPropertyName("recurso")]
    public string Recurso { get; set; } = string.Empty;

    [JsonPropertyName("sucursal")]
    public int? Sucursal { get; set; }

    [JsonPropertyName("caja")]
    public int? Caja { get; set; }

    [JsonPropertyName("forzar_recarga")]
    public bool ForzarRecarga { get; set; } = false;
}

// Respuesta de GET /api/sistema/identidad
public class IdentidadDto
{
    public string Hostname { get; set; } = string.Empty;
    public string HostMdns { get; set; } = string.Empty;
    public List<string> IpsLan { get; set; } = new();
    public int Puerto { get; set; }
    public string Version { get; set; } = string.Empty;
    public string Status { get; set; } = "ONLINE";
    public int CajaDefault { get; set; }
    public int SucursalDefault { get; set; }
}

// Overrides opcionales por peticion. sucursal/caja seleccionan la fila de
// cberp.dbo.t_banorte_usuarios; los campos manuales ganan sobre la fila.
public class TerminalConfigOverrideDto
{
    [JsonPropertyName("sucursal")]
    public int? Sucursal { get; set; }

    [JsonPropertyName("caja")]
    public int? Caja { get; set; }

    [JsonPropertyName("forzar_recarga")]
    public bool ForzarRecarga { get; set; } = false;

    public string? IpTerminal { get; set; }
    public string? Puerto { get; set; }
    public string? Usuario { get; set; }
    public string? Password { get; set; }
    public string? Modo { get; set; }
    public string? Afiliacion { get; set; }
}

// POST /api/terminal/llaves -> {}
public class TerminalLlavesRequestDto : TerminalConfigOverrideDto { }

// POST /api/terminal/cobro -> { "monto": 1500.50, "referencia": "REF-VTA99231", "monto_retiro": 100.00 }
public class TerminalCobroRequestDto : TerminalConfigOverrideDto
{
    [JsonPropertyName("monto")]
    public decimal Monto { get; set; }

    [JsonPropertyName("referencia")]
    public string Referencia { get; set; } = string.Empty;

    [JsonPropertyName("no_venta")]
    public long NoVenta { get; set; }

    [JsonPropertyName("monto_retiro")]
    public decimal MontoRetiro { get; set; } = 0m;

    // Campos de contexto para registrar en sp_registra_pago_banorte2026 e imprimir voucher
    [JsonPropertyName("usuario_pos")]
    public string UsuarioPos { get; set; } = "ADMIN";

    [JsonPropertyName("corte")]
    public int Corte { get; set; } = 1;

    [JsonPropertyName("corte_parcial")]
    public int CorteParcial { get; set; } = 1;

    [JsonPropertyName("efectivo")]
    public decimal Efectivo { get; set; } = 0m;

    [JsonPropertyName("pago_combinado")]
    public string PagoCombinado { get; set; } = string.Empty;

    [JsonPropertyName("imprimir_voucher")]
    public bool ImprimirVoucher { get; set; } = true;
}

// POST /api/terminal/retiro -> { "monto": 500.00, "monto_venta": 0 }
public class TerminalRetiroRequestDto : TerminalConfigOverrideDto
{
    [JsonPropertyName("monto")]
    public decimal Monto { get; set; }

    [JsonPropertyName("monto_venta")]
    public decimal MontoVenta { get; set; } = 0m;
}

// POST /api/terminal/cancelacion -> { "transaccion_id": "TX-88321", "monto": 1500.50, "no_venta": 99231, "reversa_venta": false }
// Si transaccion_id es una Referencia Payworks numerica de 12 digitos y se
// envia "monto" > 0, el servicio intenta la devolucion financiera real
// (DEVOLUCION via BanortePayworksWrapper) en lugar del reset de sesion.
public class TerminalCancelacionRequestDto : TerminalConfigOverrideDto
{
    [JsonPropertyName("transaccion_id")]
    public string TransaccionId { get; set; } = string.Empty;

    [JsonPropertyName("monto")]
    public decimal? Monto { get; set; }

    [JsonPropertyName("no_venta")]
    public long? NoVenta { get; set; }

    [JsonPropertyName("reversa_venta")]
    public bool ReversaVenta { get; set; } = false;
}

// POST /api/terminal/verificar -> { "numero_control": "10143022B" }
public class TerminalVerificarRequestDto : TerminalConfigOverrideDto
{
    [JsonPropertyName("numero_control")]
    public string NumeroControl { get; set; } = string.Empty;
}

// Respuesta unificada: los 18 campos del Wrapper + RawResponse + traza
public class TerminalTransaccionResponseDto
{
    public bool Aprobada { get; set; }
    public string Estado { get; set; } = string.Empty;
    public string CodigoRespuesta { get; set; } = string.Empty;
    public string MensajeRespuesta { get; set; } = string.Empty;
    public string CodigoAutorizacion { get; set; } = string.Empty;
    public string ReferenciaPayworks { get; set; } = string.Empty;

    // Eco de la "referencia" que envio el cliente en /cobro (numControl
    // interno siempre lo genera el worker: ddHHmmss + sufijo).
    public string ReferenciaCliente { get; set; } = string.Empty;

    // Identificacion de con que caja/afiliacion se proceso la operacion
    // (resueltos desde t_banorte_usuarios u overrides).
    public int Sucursal { get; set; }
    public int Caja { get; set; }
    public string IpTerminal { get; set; } = string.Empty;
    public string IdTerminal { get; set; } = string.Empty;
    public string Afiliacion { get; set; } = string.Empty;

    public string NumControl { get; set; } = string.Empty;
    public string UuidSesion { get; set; } = string.Empty;
    public decimal Monto { get; set; }
    public decimal MontoEfectivo { get; set; }
    public string VoucherTexto { get; set; } = string.Empty;
    public string Bin { get; set; } = string.Empty;
    public string Pan { get; set; } = string.Empty;
    public string TarjetaEnmascarada { get; set; } = string.Empty;
    public string ModoEntrada { get; set; } = string.Empty;
    public string UsoPin { get; set; } = string.Empty;
    public string TipoTarjeta { get; set; } = string.Empty;
    public string MarcaTarjeta { get; set; } = string.Empty;
    public string BancoEmisor { get; set; } = string.Empty;
    public string FechaExpiracion { get; set; } = string.Empty;
    public string EmvAid { get; set; } = string.Empty;
    public string EmvTvr { get; set; } = string.Empty;
    public string EmvPrefName { get; set; } = string.Empty;
    public string EmvLabel { get; set; } = string.Empty;
    public string RawResponse { get; set; } = string.Empty;
    public string UltimaTraza { get; set; } = string.Empty;

    // Campos adicionales para registro en BD y voucher
    public long? NumeroSecuencia { get; set; }
    public bool VoucherImpreso { get; set; }
    public string? ErrorImpresion { get; set; }
    public List<VoucherLineaDto>? VoucherLineas { get; set; }
}

// DTO para líneas del voucher
public class VoucherLineaDto
{
    public double Cons { get; set; }
    public string Tipo { get; set; } = string.Empty;
    public string Linea { get; set; } = string.Empty;
}

// Respuesta simplificada para POST /api/terminal/cobro
public class TerminalCobroResumenResponseDto
{
    [JsonPropertyName("aprobada")]
    public bool Aprobada { get; set; }

    [JsonPropertyName("estado")]
    public string Estado { get; set; } = string.Empty;

    [JsonPropertyName("codigoRespuesta")]
    public string CodigoRespuesta { get; set; } = string.Empty;

    [JsonPropertyName("mensajeRespuesta")]
    public string MensajeRespuesta { get; set; } = string.Empty;

    [JsonPropertyName("ventaInsertada")]
    public bool VentaInsertada { get; set; }

    [JsonPropertyName("mensajeInsercion")]
    public string MensajeInsercion { get; set; } = string.Empty;

    [JsonPropertyName("ticketImpreso")]
    public bool TicketImpreso { get; set; }

    [JsonPropertyName("mensajeTicket")]
    public string MensajeTicket { get; set; } = string.Empty;
}

// Credenciales ya resueltas para operar la terminal (ConfiguracionCajaService
// -> TerminalService). Nunca se serializa al cliente: trae Password.
public class TerminalCredencialesDto
{
    public string IpTerminal { get; set; } = string.Empty;
    public int Puerto { get; set; }
    public string PuertoStr { get; set; } = "1818";
    public string Usuario { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Modo { get; set; } = "AUT";
    public string Afiliacion { get; set; } = string.Empty;
    public string IdTerminal { get; set; } = string.Empty;
    public int Sucursal { get; set; }
    public int Caja { get; set; }
    public string Origen { get; set; } = string.Empty;
}

// GET /api/sistema/cajas: resumen consolidado por caja (impresoras + terminal)
public class RecursoCajaDto
{
    public string Recurso { get; set; } = string.Empty;
    public string NombreDispositivoLocal { get; set; } = string.Empty;
    public bool InstaladaLocal { get; set; }
}

public class CajaResumenDto
{
    public int Caja { get; set; }
    public List<RecursoCajaDto> Impresoras { get; set; } = new();
    public TerminalCajaDto? Terminal { get; set; }
    public string? IpPinpad { get; set; }
}

// GET /api/terminal/cajas?sucursal=N -> filas de t_banorte_usuarios (sin pass)
public class TerminalCajaDto
{
    public int Cia { get; set; }
    public int Sucursal { get; set; }
    public int Caja { get; set; }
    public string IdTerminal { get; set; } = string.Empty;
    public string Puerto { get; set; } = string.Empty;
    public string Afiliacion { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string Modo { get; set; } = string.Empty;
    public string Origen { get; set; } = string.Empty;
}

// GET /api/terminal/terminales?sucursal=N&verificarPing=true -> lista de terminales con estado online
public class TerminalInfoDto
{
    public int Sucursal { get; set; }
    public int Caja { get; set; }
    public string IpTerminal { get; set; } = string.Empty;
    public string Puerto { get; set; } = string.Empty;
    public string Afiliacion { get; set; } = string.Empty;
    public string Usuario { get; set; } = string.Empty;
    public string Modo { get; set; } = string.Empty;
    public bool Online { get; set; }
}

// POST /api/terminal/imprimir-voucher -> imprimir voucher de rechazo o reimpresión
public class ImprimirVoucherRequestDto : TerminalConfigOverrideDto
{
    [JsonPropertyName("transaccion_id")]
    public string TransaccionId { get; set; } = string.Empty;

    [JsonPropertyName("no_venta")]
    public long? NoVenta { get; set; }

    [JsonPropertyName("voucher_lineas")]
    public List<VoucherLineaDto>? VoucherLineas { get; set; }
}

// POST /api/biometria/huella -> { "empleado": "0003" }
// guardar=true graba la plantilla con huella_guardar (si no viene, aplica
// Biometria:GuardarEnrolamientoEnBd).
public class BiometriaHuellaRequestDto
{
    [JsonPropertyName("empleado")]
    public string Empleado { get; set; } = string.Empty;

    [JsonPropertyName("guardar")]
    public bool? Guardar { get; set; }
}

// Respuesta de POST /api/biometria/identificar ->
// { "claveEmpleado": "0003", "nombre": "...", "ticket": "..." }
// El ticket (un solo uso, vence en 60 s) se manda a POST /api/biometria/bitacora.
public class BiometriaIdentificarResponseDto
{
    [JsonPropertyName("claveEmpleado")]
    public string ClaveEmpleado { get; set; } = string.Empty;

    [JsonPropertyName("nombre")]
    public string Nombre { get; set; } = string.Empty;

    [JsonPropertyName("ticket")]
    public string Ticket { get; set; } = string.Empty;
}

// POST /api/biometria/login -> { "usuario": "...", "password": "..." }
// Valida contra cat_usuarios y el permiso CHECADOR_ADMIN del perfil (SP huella_login).
public class BiometriaLoginRequestDto
{
    [JsonPropertyName("usuario")]
    public string Usuario { get; set; } = string.Empty;

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;
}

public class BiometriaLoginResponseDto
{
    [JsonPropertyName("usuario")]
    public string Usuario { get; set; } = string.Empty;

    [JsonPropertyName("nombre")]
    public string Nombre { get; set; } = string.Empty;

    [JsonPropertyName("perfil")]
    public int Perfil { get; set; }
}

// POST /api/biometria/bitacora -> { "ticket": "...", "sucursal": 3 }
public class BiometriaBitacoraRequestDto
{
    [JsonPropertyName("ticket")]
    public string Ticket { get; set; } = string.Empty;

    [JsonPropertyName("sucursal")]
    public int? Sucursal { get; set; }
}

// resultado: "Entrada" | "Salida" | "Rechazado" (el SP no la grabo: duplicado, horario...)
public class BiometriaBitacoraResponseDto
{
    [JsonPropertyName("resultado")]
    public string Resultado { get; set; } = string.Empty;

    [JsonPropertyName("claveEmpleado")]
    public string ClaveEmpleado { get; set; } = string.Empty;

    [JsonPropertyName("nombre")]
    public string Nombre { get; set; } = string.Empty;

    [JsonPropertyName("mensaje")]
    public string Mensaje { get; set; } = string.Empty;

    [JsonPropertyName("fecha")]
    public DateTime? Fecha { get; set; }

    // Sucursal con la que se registro (la de config_ERP.mdb).
    [JsonPropertyName("sucursal")]
    public int Sucursal { get; set; }
}

// GET /api/biometria/sucursales
public class BiometriaSucursalDto
{
    [JsonPropertyName("sucursal")]
    public int Sucursal { get; set; }

    [JsonPropertyName("nombre")]
    public string Nombre { get; set; } = string.Empty;
}

// GET /api/biometria/trabajadores?sucursal=3&todas=false
public class BiometriaTrabajadorDto
{
    [JsonPropertyName("claveEmpleado")]
    public string ClaveEmpleado { get; set; } = string.Empty;

    [JsonPropertyName("nombre")]
    public string Nombre { get; set; } = string.Empty;

    [JsonPropertyName("tieneHuella")]
    public bool TieneHuella { get; set; }
}

// GET /api/biometria/huella/progreso
public class BiometriaProgresoDto
{
    [JsonPropertyName("activo")]
    public bool Activo { get; set; }

    [JsonPropertyName("empleado")]
    public string Empleado { get; set; } = string.Empty;

    [JsonPropertyName("muestras")]
    public int Muestras { get; set; }

    [JsonPropertyName("requeridas")]
    public int Requeridas { get; set; }

    [JsonPropertyName("mensaje")]
    public string Mensaje { get; set; } = string.Empty;
}

// GET /api/biometria/estado?sucursal=3
public class BiometriaEstadoDto
{
    [JsonPropertyName("sucursal")]
    public int Sucursal { get; set; }

    [JsonPropertyName("nombreSucursal")]
    public string NombreSucursal { get; set; } = string.Empty;

    [JsonPropertyName("bdConectada")]
    public bool BdConectada { get; set; }

    [JsonPropertyName("mensajeBd")]
    public string MensajeBd { get; set; } = string.Empty;

    [JsonPropertyName("fechaServidor")]
    public DateTime? FechaServidor { get; set; }

    [JsonPropertyName("huellasCargadas")]
    public int HuellasCargadas { get; set; }

    [JsonPropertyName("lectorMarca")]
    public string LectorMarca { get; set; } = string.Empty;

    [JsonPropertyName("lectorConectado")]
    public bool LectorConectado { get; set; }

    [JsonPropertyName("lectorOcupado")]
    public bool LectorOcupado { get; set; }

    [JsonPropertyName("lectorDescripcion")]
    public string LectorDescripcion { get; set; } = string.Empty;

    // Sucursal fija de la asistencia (config_ERP.mdb); 0 si no se pudo leer.
    [JsonPropertyName("sucursalAsistencia")]
    public int SucursalAsistencia { get; set; }

    [JsonPropertyName("nombreSucursalAsistencia")]
    public string NombreSucursalAsistencia { get; set; } = string.Empty;

    [JsonPropertyName("mensajeSucursalAsistencia")]
    public string MensajeSucursalAsistencia { get; set; } = string.Empty;
}


