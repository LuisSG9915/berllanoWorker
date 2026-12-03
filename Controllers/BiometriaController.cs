using berllanoWorker.Interfaces;
using berllanoWorker.Models;
using Microsoft.AspNetCore.Mvc;

namespace berllanoWorker.Controllers;

[ApiController]
[Route("api/biometria")]
public class BiometriaController : ControllerBase
{
    private readonly IBiometriaService _biometriaService;

    public BiometriaController(IBiometriaService biometriaService)
    {
        _biometriaService = biometriaService;
    }

    // 1:1 -> 1 si la huella coincide con la plantilla del empleado, 0 si no.
    [HttpPost("verificar/{empleado}")]
    public async Task<IActionResult> Verificar([FromRoute] string empleado, CancellationToken ct)
    {
        int resultado = await _biometriaService.VerificarAsync(empleado, ct);
        return Ok(resultado);
    }

    // 1:N -> { "claveEmpleado": "0003", "nombre": "...", "ticket": "..." } o 404 si nadie coincide.
    // Opcional: ?sucursal=3 (sus trabajadores se comparan primero) y ?timeout=30 (segundos).
    [HttpPost("identificar")]
    public async Task<IActionResult> Identificar([FromQuery] int? sucursal, [FromQuery] int? timeout, CancellationToken ct)
    {
        var resultado = await _biometriaService.IdentificarAsync(sucursal, timeout, ct);
        return Ok(resultado);
    }

    // Login de administracion del checador: usuario del ERP con permiso CHECADOR_ADMIN.
    // 200 { usuario, nombre, perfil } | 401 credenciales | 403 sin permiso.
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] BiometriaLoginRequestDto request, CancellationToken ct)
        => Ok(await _biometriaService.LoginAsync(request, ct));

    // Registra entrada/salida con el ticket que devolvio /identificar (un solo uso, 60 s).
    [HttpPost("bitacora")]
    public async Task<IActionResult> Bitacora([FromBody] BiometriaBitacoraRequestDto request, CancellationToken ct)
    {
        var resultado = await _biometriaService.RegistrarBitacoraAsync(request, ct);
        return Ok(resultado);
    }

    // Enrola la huella del empleado -> string Base64 de la plantilla.
    // { "empleado": "0003", "guardar": true } la guarda en la BD (huella_guardar).
    [HttpPost("huella")]
    public async Task<IActionResult> Enrolar([FromBody] BiometriaHuellaRequestDto request, CancellationToken ct)
    {
        string templateBase64 = await _biometriaService.EnrolarHuellaAsync(request.Empleado, request.Guardar, ct);
        return Ok(templateBase64);
    }

    // Avance del enrolamiento en curso (lecturas hechas / requeridas).
    [HttpGet("huella/progreso")]
    public IActionResult Progreso() => Ok(_biometriaService.ObtenerProgreso());

    [HttpDelete("huella/{empleado}")]
    public async Task<IActionResult> BorrarHuella([FromRoute] string empleado, CancellationToken ct)
    {
        await _biometriaService.BorrarHuellaAsync(empleado, ct);
        return Ok(new { status = 200, mensaje = "Huella borrada" });
    }

    // Catalogo de sucursales (selector del checador).
    [HttpGet("sucursales")]
    public async Task<IActionResult> Sucursales(CancellationToken ct)
        => Ok(await _biometriaService.ObtenerSucursalesAsync(ct));

    // Trabajadores activos de la sucursal (todas=true: de todas) con indicador de huella.
    [HttpGet("trabajadores")]
    public async Task<IActionResult> Trabajadores([FromQuery] int? sucursal, [FromQuery] bool todas, CancellationToken ct)
        => Ok(await _biometriaService.ObtenerTrabajadoresAsync(sucursal, todas, ct));

    // Hora del servidor SQL, sucursal, estado del lector y huellas cargadas.
    [HttpGet("estado")]
    public async Task<IActionResult> Estado([FromQuery] int? sucursal, CancellationToken ct)
        => Ok(await _biometriaService.ObtenerEstadoAsync(sucursal, ct));

    // Cancela la lectura en curso y libera el lector.
    [HttpPost("cancelar")]
    public IActionResult Cancelar()
    {
        _biometriaService.CancelarLectura();
        return Ok(new { status = 200, mensaje = "Lectura cancelada" });
    }

    // Fuerza la recarga del padron de huellas desde cberp.
    [HttpPost("recargar-cache")]
    public async Task<IActionResult> RecargarCache(CancellationToken ct)
    {
        await _biometriaService.RecargarCacheHuellasAsync(ct);
        return Ok(new { status = 200, mensaje = "Padron de huellas recargado" });
    }
}
