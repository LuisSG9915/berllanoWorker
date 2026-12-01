namespace berllanoWorker.Interfaces;

// Plantilla ya registrada (bytes en el formato propio de la marca del lector).
public sealed record PlantillaHuella(string Clave, byte[] Bytes);

// Clave = null y MalaCalidad = false -> nadie coincide.
public sealed record ResultadoIdentificacion(string? Clave, bool MalaCalidad);

// Plantilla = null cuando DuplicadoDe trae la clave de quien ya tiene esa huella.
public sealed record ResultadoEnrolamiento(byte[]? Plantilla, string? DuplicadoDe);

public sealed record ProgresoEnrolamiento(int Muestras, int Requeridas, string Mensaje);

public sealed record EstadoLector(string Marca, bool Conectado, bool Ocupado, string Descripcion);

// Abstraccion del lector de huellas. Cada marca (DigitalPersona, ZKTeco, SecuGen...)
// implementa esta interfaz; la captura y la comparacion son de la marca porque las
// plantillas NO son compatibles entre fabricantes. Los servicios (BiometriaService,
// ChecadorService) solo hablan con esta interfaz y con la base de datos.
//
// Todas las operaciones toman el lector en exclusiva: si ya hay otra en curso
// lanzan HardwareBusyException (423).
public interface ILectorHuella
{
    string Marca { get; }

    EstadoLector ObtenerEstado();

    // 1:1 contra una plantilla.
    Task<bool> VerificarAsync(byte[] plantilla, TimeSpan timeout, CancellationToken ct);

    // 1:N: espera un dedo y lo compara contra el padron. Si no hay coincidencia y se
    // pasa 'padronRefrescado', se pide el padron fresco y se compara una vez mas con
    // la misma lectura (para huellas dadas de alta en otro equipo hace poco).
    Task<ResultadoIdentificacion> IdentificarAsync(
        IReadOnlyList<PlantillaHuella> padron,
        TimeSpan timeout,
        CancellationToken ct,
        Func<CancellationToken, Task<IReadOnlyList<PlantillaHuella>?>>? padronRefrescado = null);

    // Enrolamiento: captura las muestras que necesite la marca. Con la primera lectura
    // valida revisa que el dedo no este ya en 'padronDuplicados'.
    Task<ResultadoEnrolamiento> EnrolarAsync(
        IReadOnlyList<PlantillaHuella> padronDuplicados,
        IProgress<ProgresoEnrolamiento>? progreso,
        TimeSpan timeoutPorMuestra,
        CancellationToken ct);

    // Cancela la operacion en curso (si hay) y libera el lector.
    void CancelarOperacion();
}
