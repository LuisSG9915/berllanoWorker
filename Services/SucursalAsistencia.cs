using System.Data.OleDb;
using berllanoWorker.Exceptions;

namespace berllanoWorker.Services;

// Sucursal con la que se registra la asistencia (bitacora): la fija el
// config_ERP.mdb del POS (T_Configuraciones_Globales.clave_sucursal), no la manda
// el cliente. Ruta en Biometria:ConfigErp (vacio = usar Biometria:Sucursal).
// Al registrar asistencia se lee el archivo en ese momento; para la pantalla se
// relee cada 30 s. Si el archivo falla se usa el ultimo valor leido.
public sealed class SucursalAsistencia
{
    private const string RutaDefault = @"C:\asesor ps\config_ERP.mdb";
    // Para la pantalla (estado). Al registrar asistencia siempre se lee el archivo.
    private static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);

    private readonly ILogger<SucursalAsistencia> _logger;
    private readonly string _ruta;
    private readonly int _sucursalConfig;
    private readonly object _lock = new();
    private int? _ultima;
    private DateTime _leidaUtc = DateTime.MinValue;
    private string _error = "";

    public SucursalAsistencia(IConfiguration configuration, ILogger<SucursalAsistencia> logger)
    {
        _logger = logger;
        _ruta = (configuration["Biometria:ConfigErp"] ?? RutaDefault).Trim();
        _sucursalConfig = configuration.GetValue("Biometria:Sucursal", 0);
    }

    public string Origen => _ruta.Length > 0 ? _ruta : "Biometria:Sucursal";

    /// <summary>Ultimo error al leer el archivo ("" si la ultima lectura fue correcta).</summary>
    public string Error => _error;

    /// <param name="fresca">true = leer el archivo ahora (registro de asistencia).</param>
    public int Obtener(bool fresca = false)
    {
        if (_ruta.Length == 0)
        {
            if (_sucursalConfig > 0) return _sucursalConfig;
            throw new HardwareDisconnectedException("No hay sucursal de asistencia: configure Biometria:ConfigErp o Biometria:Sucursal en el worker.");
        }

        lock (_lock)
        {
            if (!fresca && _ultima is { } vigente && DateTime.UtcNow - _leidaUtc < Vigencia) return vigente;
            try
            {
                var suc = Leer();
                if (_ultima != suc)
                    _logger.LogInformation("Sucursal de asistencia {Suc} (de {Ruta}).", suc, _ruta);
                _ultima = suc;
                _leidaUtc = DateTime.UtcNow;
                _error = "";
                return suc;
            }
            catch (Exception ex)
            {
                _error = $"No se pudo leer la sucursal de {_ruta}: {ex.Message}";
                _logger.LogWarning("{Error}", _error);
                if (_ultima is { } anterior) return anterior;
                throw new HardwareDisconnectedException(_error);
            }
        }
    }

    private int Leer()
    {
        if (!File.Exists(_ruta)) throw new FileNotFoundException("no existe el archivo");
        // Jet 4.0 viene con Windows (32 bits; el worker es x86). Solo lectura: el POS
        // puede seguir usando el archivo.
        var cs = $"Provider=Microsoft.Jet.OLEDB.4.0;Data Source={_ruta};Mode=Read";
        using var cn = new OleDbConnection(cs);
        cn.Open();
        using var cmd = new OleDbCommand("SELECT TOP 1 clave_sucursal FROM T_Configuraciones_Globales", cn);
        var v = cmd.ExecuteScalar();
        if (v is null || v is DBNull || Convert.ToInt32(v) <= 0)
            throw new InvalidOperationException("T_Configuraciones_Globales sin clave_sucursal");
        return Convert.ToInt32(v);
    }
}
