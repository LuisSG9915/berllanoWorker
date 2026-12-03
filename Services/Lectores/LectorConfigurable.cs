using System.Data;
using berllanoWorker.Interfaces;
using Microsoft.Data.SqlClient;

namespace berllanoWorker.Services.Lectores;

// ILectorHuella que delega en la marca configurada en la base LOCAL (db_pos):
//   EXEC dbo.huella_lector @equipo  -> marca (cat_RecursosWorker, Recurso = 'LectorHuella',
//   NombreDispositivoLocal = marca; renglon del equipo o '*' para toda la sucursal).
// Se consulta al iniciar y cada 5 minutos. Si la base no responde se queda la marca
// actual (al iniciar: Biometria:Marca del appsettings). Una operacion en curso termina
// con el lector con el que empezo; las siguientes usan la marca nueva.
public sealed class LectorConfigurable : ILectorHuella, IDisposable
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(5);

    private readonly IServiceProvider _sp;
    private readonly ILogger<LectorConfigurable> _logger;
    private readonly string _connString;
    private readonly string _equipo;
    private readonly Dictionary<string, ILectorHuella> _creados = new();
    private readonly SemaphoreSlim _refrescando = new(1, 1);
    private readonly System.Threading.Timer _timer;
    private volatile ILectorHuella _actual;
    private bool _leidoDeBd;

    public LectorConfigurable(IServiceProvider sp, IConfiguration configuration, ILogger<LectorConfigurable> logger)
    {
        _sp = sp;
        _logger = logger;
        _connString = configuration.GetConnectionString("pos") is { Length: > 0 } pos
            ? pos
            : configuration.GetConnectionString("cberp") ?? string.Empty;
        _equipo = configuration["Biometria:Equipo"] is { Length: > 0 } eq ? eq.Trim() : Environment.MachineName;

        var marcaInicial = configuration["Biometria:Marca"] is { Length: > 0 } m ? m : "DigitalPersona";
        _actual = Obtener(marcaInicial);
        _logger.LogInformation("Lector inicial {Marca} (appsettings); se consulta cat_RecursosWorker para el equipo {Equipo}.",
            marcaInicial, _equipo);

        _timer = new System.Threading.Timer(_ => _ = RefrescarAsync(), null, TimeSpan.Zero, Intervalo);
    }

    public string Marca => _actual.Marca;

    public EstadoLector ObtenerEstado() => _actual.ObtenerEstado();

    public Task<bool> VerificarAsync(byte[] plantilla, TimeSpan timeout, CancellationToken ct)
        => _actual.VerificarAsync(plantilla, timeout, ct);

    public Task<ResultadoIdentificacion> IdentificarAsync(IReadOnlyList<PlantillaHuella> padron, TimeSpan timeout,
        CancellationToken ct, Func<CancellationToken, Task<IReadOnlyList<PlantillaHuella>?>>? padronRefrescado = null)
        => _actual.IdentificarAsync(padron, timeout, ct, padronRefrescado);

    public Task<ResultadoEnrolamiento> EnrolarAsync(IReadOnlyList<PlantillaHuella> padronDuplicados,
        IProgress<ProgresoEnrolamiento>? progreso, TimeSpan timeoutPorMuestra, CancellationToken ct)
        => _actual.EnrolarAsync(padronDuplicados, progreso, timeoutPorMuestra, ct);

    public void CancelarOperacion()
    {
        lock (_creados)
            foreach (var l in _creados.Values) l.CancelarOperacion();
    }

    // Una instancia por marca: si se regresa a una marca ya usada se reutiliza.
    private ILectorHuella Obtener(string marca)
    {
        var clave = FabricaLector.Normalizar(marca);
        lock (_creados)
        {
            if (!_creados.TryGetValue(clave, out var lector))
                _creados[clave] = lector = FabricaLector.Crear(marca, _sp);
            return lector;
        }
    }

    private async Task RefrescarAsync()
    {
        if (!await _refrescando.WaitAsync(0)) return;
        try
        {
            string? marca;
            await using (var cn = new SqlConnection(_connString))
            {
                await cn.OpenAsync();
                await using var cmd = new SqlCommand("dbo.huella_lector", cn)
                {
                    CommandType = CommandType.StoredProcedure,
                    CommandTimeout = 10,
                };
                cmd.Parameters.Add("@equipo", SqlDbType.VarChar, 60).Value = _equipo;
                marca = Convert.ToString(await cmd.ExecuteScalarAsync())?.Trim();
            }

            if (string.IsNullOrEmpty(marca))
            {
                _logger.LogWarning("cat_RecursosWorker no tiene recurso LectorHuella activo para {Equipo}; se mantiene {Marca}.",
                    _equipo, _actual.Marca);
                return;
            }

            if (!_leidoDeBd)
            {
                _leidoDeBd = true;
                _logger.LogInformation("Lector configurado en cat_RecursosWorker para {Equipo}: {Marca}.", _equipo, marca);
            }

            if (FabricaLector.Normalizar(marca) != FabricaLector.Normalizar(_actual.Marca))
            {
                _logger.LogInformation("Lector de huellas: {Anterior} -> {Nueva} (cat_RecursosWorker, equipo {Equipo}).",
                    _actual.Marca, marca, _equipo);
                _actual = Obtener(marca);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo consultar el lector en cat_RecursosWorker: {Msg}. Se mantiene {Marca}.",
                ex.Message, _actual.Marca);
        }
        finally
        {
            _refrescando.Release();
        }
    }

    public void Dispose() => _timer.Dispose();
}
