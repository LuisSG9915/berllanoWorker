using berllanoWorker.Models;

namespace berllanoWorker.Interfaces;

public interface IBiometriaService
{
    Task<int> VerificarAsync(string empleado, CancellationToken ct = default);
    Task<BiometriaIdentificarResponseDto> IdentificarAsync(int? sucursal = null, int? timeoutSegundos = null, CancellationToken ct = default);
    Task<string> EnrolarHuellaAsync(string empleado, bool? guardar = null, CancellationToken ct = default);
    Task RecargarCacheHuellasAsync(CancellationToken ct = default);

    // Checador
    Task<BiometriaLoginResponseDto> LoginAsync(BiometriaLoginRequestDto request, CancellationToken ct = default);
    Task<BiometriaBitacoraResponseDto> RegistrarBitacoraAsync(BiometriaBitacoraRequestDto request, CancellationToken ct = default);
    Task<List<BiometriaSucursalDto>> ObtenerSucursalesAsync(CancellationToken ct = default);
    Task<List<BiometriaTrabajadorDto>> ObtenerTrabajadoresAsync(int? sucursal, bool todas, CancellationToken ct = default);
    Task BorrarHuellaAsync(string empleado, CancellationToken ct = default);
    Task<BiometriaEstadoDto> ObtenerEstadoAsync(int? sucursal, CancellationToken ct = default);
    BiometriaProgresoDto ObtenerProgreso();
    void CancelarLectura();
}
