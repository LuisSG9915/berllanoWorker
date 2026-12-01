using berllanoWorker.Exceptions;
using berllanoWorker.Interfaces;

namespace berllanoWorker.Services.Lectores;

// Se usa cuando Biometria:Marca trae una marca que el worker todavia no soporta.
// El resto del worker (impresion, terminal) sigue funcionando; la biometria responde 503.
public sealed class LectorNoDisponible : ILectorHuella
{
    private readonly string _motivo;

    public LectorNoDisponible(string marca, string motivo)
    {
        Marca = marca;
        _motivo = motivo;
    }

    public string Marca { get; }

    public EstadoLector ObtenerEstado() => new(Marca, false, false, _motivo);

    public void CancelarOperacion() { }

    public Task<bool> VerificarAsync(byte[] plantilla, TimeSpan timeout, CancellationToken ct)
        => throw new HardwareDisconnectedException(_motivo);

    public Task<ResultadoIdentificacion> IdentificarAsync(IReadOnlyList<PlantillaHuella> padron, TimeSpan timeout,
        CancellationToken ct, Func<CancellationToken, Task<IReadOnlyList<PlantillaHuella>?>>? padronRefrescado = null)
        => throw new HardwareDisconnectedException(_motivo);

    public Task<ResultadoEnrolamiento> EnrolarAsync(IReadOnlyList<PlantillaHuella> padronDuplicados,
        IProgress<ProgresoEnrolamiento>? progreso, TimeSpan timeoutPorMuestra, CancellationToken ct)
        => throw new HardwareDisconnectedException(_motivo);
}
