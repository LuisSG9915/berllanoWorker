using System.Collections.Concurrent;
using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using berllanoWorker.Exceptions;
using berllanoWorker.Interfaces;
using berllanoWorker.Models;
using Microsoft.Data.SqlClient;

namespace berllanoWorker.Services;

// Biometria (/api/biometria/*): la usan el PWA y el Checador.
//
// - La captura y comparacion de huellas la hace ILectorHuella (marca en Biometria:Marca).
// - TODO acceso a datos de huella va por procedimientos almacenados; el worker no
//   conoce la tabla de trabajadores (cada base define sus SP sobre su propia tabla):
//     huella_padron                          -> clave_empleado, nombre, sucursal, huella (activos con huella)
//     huella_obtener         @clave_empleado -> huella
//     huella_empleado_activo @clave_empleado -> nombre (sin filas = no existe / no activo)
//     huella_guardar         @clave_empleado, @huella -> filas
//     huella_borrar          @clave_empleado -> filas
//     huella_trabajadores    @sucursal, @todas -> clave_empleado, nombre, tiene_huella
//     huella_registrar_asistencia @clave_empleado, @sucursal -> resultado, mensaje, fecha
//     huella_sucursales                      -> sucursal, nombre
//     huella_fecha_servidor                  -> fecha (hora oficial de la asistencia)
// - Conexion: ConnectionStrings:pos (db_pos de la sucursal, cuyos huella_* llaman
//   a CBERP); si no existe se usa ConnectionStrings:cberp.
// - La sucursal de la asistencia la fija config_ERP.mdb (SucursalAsistencia); la
//   del cliente solo aplica a la lista de trabajadores y al orden del padron.
// - El padron se cachea en memoria (CacheHuellasMinutos) con respaldo en
//   ArchivoCacheLocal (JSON base64) para cortes de WAN.
// - Identificar y registrar en bitacora son dos llamadas: identificar entrega un
//   ticket de un solo uso (60 s) y la bitacora solo acepta ese ticket, asi nadie
//   puede registrar asistencia de otro sin poner el dedo.
public class BiometriaService : IBiometriaService
{
    private sealed record EntradaPadron(string Clave, string Nombre, int Sucursal, byte[] Bytes);
    private sealed record EntradaArchivo(string Clave, string Nombre, int Sucursal, string Huella);
    private sealed record CacheArchivo(DateTime ActualizadoUtc, List<EntradaArchivo> Padron);
    private sealed record Ticket(string Clave, string Nombre, DateTime VenceUtc);

    private static readonly TimeSpan VigenciaTicket = TimeSpan.FromSeconds(60);

    private readonly ILogger<BiometriaService> _logger;
    private readonly ILectorHuella _lector;
    private readonly SucursalAsistencia _sucursalAsistencia;
    private readonly string _connString;
    private readonly TimeSpan _timeoutCaptura;
    private readonly TimeSpan _cacheHuellas;
    private readonly string _archivoCacheLocal;
    private readonly bool _guardarEnrolamientoEnBd;
    private readonly int _sucursalDefault;

    private readonly SemaphoreSlim _cacheLoadLock = new(1, 1);
    private readonly SemaphoreSlim _cacheSaveLock = new(1, 1);
    private volatile List<EntradaPadron> _padron = new();
    private DateTime _padronCargadoUtc = DateTime.MinValue;

    private readonly ConcurrentDictionary<string, Ticket> _tickets = new();
    private volatile BiometriaProgresoDto _progreso = new();

    public BiometriaService(IConfiguration configuration, ILectorHuella lector, SucursalAsistencia sucursalAsistencia,
        ILogger<BiometriaService> logger)
    {
        _logger = logger;
        _lector = lector;
        _sucursalAsistencia = sucursalAsistencia;
        _connString = configuration.GetConnectionString("pos") is { Length: > 0 } pos
            ? pos
            : configuration.GetConnectionString("cberp") ?? string.Empty;
        _timeoutCaptura = TimeSpan.FromSeconds(configuration.GetValue("Biometria:TimeoutCapturaSegundos", 15));
        _cacheHuellas = TimeSpan.FromMinutes(configuration.GetValue("Biometria:CacheHuellasMinutos", 10));
        _archivoCacheLocal = configuration.GetValue<string>("Biometria:ArchivoCacheLocal")
            ?? @"C:\berllanoWorker\data\huellas_cache.json";
        _guardarEnrolamientoEnBd = configuration.GetValue("Biometria:GuardarEnrolamientoEnBd", false);
        _sucursalDefault = configuration.GetValue("Biometria:Sucursal", 0) is > 0 and var s
            ? s
            : configuration.GetValue("CajaLocal:SucursalDefault", 0);
    }

    private int Suc(int? sucursal) => sucursal is > 0 ? sucursal.Value : _sucursalDefault;

    // -----------------------------------------------------------------
    // 1:1 — verificar la huella de UN empleado contra su plantilla
    // -----------------------------------------------------------------
    public async Task<int> VerificarAsync(string empleado, CancellationToken ct = default)
    {
        var emp = Clave(empleado);

        // Sin plantilla registrada no se enciende el lector: 404 inmediato.
        var templateBytes = await ObtenerHuellaEmpleadoAsync(emp, ct);
        if (templateBytes is null || templateBytes.Length == 0)
            throw new HardwareNotFoundException($"El empleado '{emp}' no tiene huella registrada.");

        return await _lector.VerificarAsync(templateBytes, _timeoutCaptura, ct) ? 1 : 0;
    }

    // -----------------------------------------------------------------
    // 1:N — identificar quien puso el dedo contra todo el padron activo
    // -----------------------------------------------------------------
    public async Task<BiometriaIdentificarResponseDto> IdentificarAsync(
        int? sucursal = null, int? timeoutSegundos = null, CancellationToken ct = default)
    {
        var suc = Suc(sucursal);
        var timeout = timeoutSegundos is > 0
            ? TimeSpan.FromSeconds(Math.Clamp(timeoutSegundos.Value, 5, 120))
            : _timeoutCaptura;

        var padron = await PadronAsync(forzar: false, ct);

        var r = await _lector.IdentificarAsync(Ordenar(padron, suc), timeout, ct, async tok =>
        {
            // Sin coincidencia y padron con mas de 1 minuto: se recarga una vez
            // (huella dada de alta en otro equipo hace poco).
            if (DateTime.UtcNow - _padronCargadoUtc < TimeSpan.FromMinutes(1)) return null;
            try { return Ordenar(await PadronAsync(forzar: true, tok), suc); }
            catch (Exception ex) { _logger.LogWarning("Recarga de padron fallida: {Msg}", ex.Message); return null; }
        });

        if (r.MalaCalidad)
            throw new HardwareNotFoundException("Muestra de huella de mala calidad, intente de nuevo.");
        if (r.Clave is null)
            throw new HardwareNotFoundException("Huella no identificada en el padron de trabajadores.");

        var nombre = _padron.FirstOrDefault(p => p.Clave == r.Clave)?.Nombre ?? "";
        return new BiometriaIdentificarResponseDto
        {
            ClaveEmpleado = r.Clave,
            Nombre = nombre,
            Ticket = EmitirTicket(r.Clave, nombre),
        };
    }

    private static List<PlantillaHuella> Ordenar(List<EntradaPadron> padron, int suc)
        => padron.OrderByDescending(p => p.Sucursal == suc)   // los de esta sucursal primero
                 .Select(p => new PlantillaHuella(p.Clave, p.Bytes))
                 .ToList();

    private string EmitirTicket(string clave, string nombre)
    {
        var ahora = DateTime.UtcNow;
        foreach (var (k, t) in _tickets)
            if (t.VenceUtc < ahora) _tickets.TryRemove(k, out _);

        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _tickets[id] = new Ticket(clave, nombre, ahora + VigenciaTicket);
        return id;
    }

    // -----------------------------------------------------------------
    // Bitacora — registra entrada/salida de quien se identifico
    // -----------------------------------------------------------------
    public async Task<BiometriaBitacoraResponseDto> RegistrarBitacoraAsync(
        BiometriaBitacoraRequestDto request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Ticket)
            || !_tickets.TryRemove(request.Ticket.Trim(), out var ticket)
            || ticket.VenceUtc < DateTime.UtcNow)
            throw new HardwareValidationException("Lectura de huella vencida o no valida, vuelva a colocar el dedo.");

        // Fija: config_ERP.mdb. request.Sucursal se ignora (compatibilidad).
        var suc = _sucursalAsistencia.Obtener(fresca: true);
        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_registrar_asistencia", 30);
        cmd.Parameters.Add("@clave_empleado", SqlDbType.NVarChar, 20).Value = ticket.Clave;
        cmd.Parameters.Add("@sucursal", SqlDbType.Int).Value = suc;
        await using var rd = await cmd.ExecuteReaderAsync(ct);

        // reg_bitacora2 puede devolver sus propios conjuntos: se busca el nuestro.
        var dto = new BiometriaBitacoraResponseDto { ClaveEmpleado = ticket.Clave, Nombre = ticket.Nombre, Sucursal = suc };
        do
        {
            if (rd.FieldCount == 3 && rd.GetName(0).Equals("resultado", StringComparison.OrdinalIgnoreCase)
                && await rd.ReadAsync(ct))
            {
                dto.Resultado = rd.IsDBNull(0) ? "" : rd.GetString(0).Trim();
                dto.Mensaje = rd.IsDBNull(1) ? "" : rd.GetString(1).Trim();
                dto.Fecha = rd.IsDBNull(2) ? null : rd.GetDateTime(2);
            }
        } while (await rd.NextResultAsync(ct));

        if (string.IsNullOrEmpty(dto.Resultado))
            throw new HardwareValidationException("El procedimiento huella_registrar_asistencia no devolvio resultado.");

        _logger.LogInformation("Bitacora suc {Suc}: {Clave} {Nombre} -> {Res} {Fecha:HH:mm:ss} {Msg}",
            suc, dto.ClaveEmpleado, dto.Nombre, dto.Resultado, dto.Fecha, dto.Mensaje);
        return dto;
    }

    // -----------------------------------------------------------------
    // Enrolamiento — captura N muestras y consolida la plantilla
    // -----------------------------------------------------------------
    public async Task<string> EnrolarHuellaAsync(string empleado, bool? guardar = null, CancellationToken ct = default)
    {
        var emp = Clave(empleado);
        var guardarEnBd = guardar ?? _guardarEnrolamientoEnBd;

        // Si se va a guardar, el empleado debe existir y estar activo ANTES de encender el lector.
        if (guardarEnBd && await NombreEmpleadoActivoAsync(emp, ct) is null)
            throw new HardwareNotFoundException($"El empleado '{emp}' no existe o no esta activo.");

        // Para revisar que el dedo no pertenezca a otro trabajador.
        List<EntradaPadron> padron;
        try { padron = await PadronAsync(forzar: guardarEnBd, ct); }
        catch (HardwareDisconnectedException) when (!guardarEnBd) { padron = new(); }
        var otros = padron.Where(p => !p.Clave.Equals(emp, StringComparison.OrdinalIgnoreCase))
                          .Select(p => new PlantillaHuella(p.Clave, p.Bytes))
                          .ToList();

        Progreso(emp, 0, 0, "Coloque el dedo en el lector.");
        try
        {
            var r = await _lector.EnrolarAsync(otros, new ProgresoDirecto(this, emp), _timeoutCaptura, ct);
            if (r.DuplicadoDe is not null)
            {
                var dueno = padron.FirstOrDefault(p => p.Clave == r.DuplicadoDe)?.Nombre;
                _logger.LogWarning("Enrolamiento de {Emp}: el dedo ya pertenece a {Dueno}.", emp, r.DuplicadoDe);
                throw new HardwareValidationException($"Esa huella ya esta registrada a {r.DuplicadoDe} - {dueno}.");
            }

            var templateBytes = r.Plantilla
                ?? throw new HardwareValidationException("El enrolamiento no produjo plantilla, intenta de nuevo.");

            if (guardarEnBd)
            {
                await GuardarHuellaBdAsync(emp, templateBytes, ct);
                _logger.LogInformation("Huella registrada: {Emp} ({Marca}).", emp, _lector.Marca);
                try { await PadronAsync(forzar: true, ct); } catch { /* se recarga en la siguiente lectura */ }
                Progreso(emp, _progreso.Requeridas, _progreso.Requeridas, "Huella guardada correctamente.");
            }

            return Convert.ToBase64String(templateBytes);
        }
        catch (HardwareException ex)
        {
            Progreso(emp, _progreso.Muestras, _progreso.Requeridas, ex.Message);
            throw;
        }
        finally
        {
            var p = _progreso;
            _progreso = new BiometriaProgresoDto
            {
                Activo = false, Empleado = p.Empleado, Muestras = p.Muestras, Requeridas = p.Requeridas, Mensaje = p.Mensaje,
            };
        }
    }

    public BiometriaProgresoDto ObtenerProgreso() => _progreso;

    public void CancelarLectura() => _lector.CancelarOperacion();

    private void Progreso(string emp, int muestras, int requeridas, string mensaje)
        => _progreso = new BiometriaProgresoDto
        {
            Activo = true, Empleado = emp, Muestras = muestras, Requeridas = requeridas, Mensaje = mensaje,
        };

    // IProgress sin SynchronizationContext: actualiza el estado al momento.
    private sealed class ProgresoDirecto(BiometriaService svc, string emp) : IProgress<ProgresoEnrolamiento>
    {
        public void Report(ProgresoEnrolamiento p) => svc.Progreso(emp, p.Muestras, p.Requeridas, p.Mensaje);
    }

    public async Task BorrarHuellaAsync(string empleado, CancellationToken ct = default)
    {
        var emp = Clave(empleado);
        await using (var cn = await AbrirConexionAsync(ct))
        await using (var cmd = Sp(cn, "huella_borrar", 15))
        {
            cmd.Parameters.Add("@clave_empleado", SqlDbType.NVarChar, 20).Value = emp;
            if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct) ?? 0) == 0)
                throw new HardwareNotFoundException($"El empleado '{emp}' no existe.");
        }
        _logger.LogInformation("Huella borrada: {Emp}.", emp);
        try { await PadronAsync(forzar: true, ct); } catch { /* se recarga en la siguiente lectura */ }
    }

    // Fuerza recarga del padron (con respaldo en archivo local).
    public Task RecargarCacheHuellasAsync(CancellationToken ct = default) => PadronAsync(forzar: true, ct);

    // -----------------------------------------------------------------
    // Login de administracion del checador (usuarios y perfiles del ERP)
    // -----------------------------------------------------------------
    public async Task<BiometriaLoginResponseDto> LoginAsync(BiometriaLoginRequestDto request, CancellationToken ct = default)
    {
        var usuario = request.Usuario?.Trim() ?? "";
        var password = request.Password ?? "";
        if (usuario.Length == 0 || usuario.Length > 40 || password.Length == 0 || password.Length > 26)
            throw new CredencialesInvalidasException("Usuario o contraseña incorrectos.");

        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_login", 15);
        cmd.Parameters.Add("@usuario", SqlDbType.NVarChar, 40).Value = usuario;
        cmd.Parameters.Add("@password", SqlDbType.NVarChar, 26).Value = password;
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct))
            throw new HardwareValidationException("El procedimiento huella_login no devolvio resultado.");

        var resultado = rd.GetString(0).Trim();
        var dto = new BiometriaLoginResponseDto
        {
            Usuario = rd.IsDBNull(1) ? usuario : rd.GetString(1).Trim(),
            Nombre = rd.IsDBNull(2) ? "" : rd.GetString(2).Trim(),
            Perfil = rd.IsDBNull(3) ? 0 : Convert.ToInt32(rd.GetValue(3)),
        };

        switch (resultado)
        {
            case "OK":
                _logger.LogInformation("Login checador: acceso concedido a {Usuario} (perfil {Perfil}).", dto.Usuario, dto.Perfil);
                return dto;
            case "SIN_PERMISO":
                _logger.LogWarning("Login checador: {Usuario} (perfil {Perfil}) sin permiso CHECADOR_ADMIN.", dto.Usuario, dto.Perfil);
                throw new AccesoDenegadoException("Acceso denegado: su perfil no tiene permiso para administrar el checador.");
            default:
                _logger.LogWarning("Login checador: credenciales incorrectas para {Usuario}.", usuario);
                throw new CredencialesInvalidasException("Usuario o contraseña incorrectos.");
        }
    }

    // -----------------------------------------------------------------
    // Consultas para la pantalla del checador
    // -----------------------------------------------------------------
    public async Task<List<BiometriaTrabajadorDto>> ObtenerTrabajadoresAsync(int? sucursal, bool todas, CancellationToken ct = default)
    {
        var lista = new List<BiometriaTrabajadorDto>();
        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_trabajadores", 30);
        cmd.Parameters.Add("@sucursal", SqlDbType.Int).Value = Suc(sucursal);
        cmd.Parameters.Add("@todas", SqlDbType.Bit).Value = todas;
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            lista.Add(new BiometriaTrabajadorDto
            {
                ClaveEmpleado = Convert.ToString(rd.GetValue(0))?.Trim() ?? "",
                Nombre = rd.IsDBNull(1) ? "" : rd.GetString(1).Trim(),
                TieneHuella = !rd.IsDBNull(2) && Convert.ToInt32(rd.GetValue(2)) == 1,
            });
        }
        return lista;
    }

    public async Task<List<BiometriaSucursalDto>> ObtenerSucursalesAsync(CancellationToken ct = default)
    {
        var lista = new List<BiometriaSucursalDto>();
        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_sucursales", 15);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            lista.Add(new BiometriaSucursalDto
            {
                Sucursal = Convert.ToInt32(rd.GetValue(0)),
                Nombre = rd.IsDBNull(1) ? "" : Convert.ToString(rd.GetValue(1))!.Trim(),
            });
        }
        return lista;
    }

    public async Task<BiometriaEstadoDto> ObtenerEstadoAsync(int? sucursal, CancellationToken ct = default)
    {
        var lector = _lector.ObtenerEstado();
        var dto = new BiometriaEstadoDto
        {
            Sucursal = Suc(sucursal),
            LectorMarca = lector.Marca,
            LectorConectado = lector.Conectado,
            LectorOcupado = lector.Ocupado,
            LectorDescripcion = lector.Descripcion,
        };

        try { dto.SucursalAsistencia = _sucursalAsistencia.Obtener(); }
        catch (HardwareException ex) { dto.MensajeSucursalAsistencia = ex.Message; }
        if (dto.MensajeSucursalAsistencia.Length == 0) dto.MensajeSucursalAsistencia = _sucursalAsistencia.Error;

        try
        {
            await using (var cn = await AbrirConexionAsync(ct))
            await using (var cmd = Sp(cn, "huella_fecha_servidor", 10))
                dto.FechaServidor = Convert.ToDateTime(await cmd.ExecuteScalarAsync(ct));
            dto.BdConectada = true;

            var sucursales = await ObtenerSucursalesAsync(ct);
            dto.NombreSucursal = sucursales.FirstOrDefault(s => s.Sucursal == dto.Sucursal)?.Nombre ?? "";
            dto.NombreSucursalAsistencia = sucursales.FirstOrDefault(s => s.Sucursal == dto.SucursalAsistencia)?.Nombre ?? "";
        }
        catch (Exception ex) when (ex is SqlException or HardwareException or InvalidCastException)
        {
            dto.MensajeBd = ex.Message;
        }

        try { await PadronAsync(forzar: false, ct); }
        catch (Exception ex) { _logger.LogWarning("No se pudo cargar el padron de huellas: {Msg}", ex.Message); }
        dto.HuellasCargadas = _padron.Count;
        return dto;
    }

    // -----------------------------------------------------------------
    // Base de datos (solo procedimientos almacenados)
    // -----------------------------------------------------------------
    private static string Clave(string empleado)
    {
        if (string.IsNullOrWhiteSpace(empleado))
            throw new HardwareValidationException("El parametro 'empleado' es obligatorio.");
        var emp = empleado.Trim();
        if (emp.Length > 20)
            throw new HardwareValidationException("Clave de empleado no valida.");
        return emp;
    }

    private static SqlCommand Sp(SqlConnection cn, string nombre, int timeout)
        => new($"dbo.{nombre}", cn) { CommandType = CommandType.StoredProcedure, CommandTimeout = timeout };

    private async Task<byte[]?> ObtenerHuellaEmpleadoAsync(string empleado, CancellationToken ct)
    {
        try
        {
            await using var cn = await AbrirConexionAsync(ct);
            await using var cmd = Sp(cn, "huella_obtener", 10);
            cmd.Parameters.Add("@clave_empleado", SqlDbType.NVarChar, 20).Value = empleado;
            return await cmd.ExecuteScalarAsync(ct) as byte[]; // null = sin huella -> 404
        }
        catch (Exception ex) when (ex is HardwareDisconnectedException or SqlException or TimeoutException)
        {
            _logger.LogWarning("Base de datos inalcanzable para huella de {Emp}: {Msg}. Usando cache local.", empleado, ex.Message);
        }

        // Respaldo WAN: el padron cacheado (memoria/archivo).
        var padron = await PadronAsync(forzar: false, ct);
        return padron.FirstOrDefault(p => p.Clave.Equals(empleado, StringComparison.OrdinalIgnoreCase))?.Bytes;
    }

    private async Task<string?> NombreEmpleadoActivoAsync(string empleado, CancellationToken ct)
    {
        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_empleado_activo", 10);
        cmd.Parameters.Add("@clave_empleado", SqlDbType.NVarChar, 20).Value = empleado;
        return Convert.ToString(await cmd.ExecuteScalarAsync(ct))?.Trim() is { Length: > 0 } n ? n : null;
    }

    private async Task GuardarHuellaBdAsync(string empleado, byte[] templateBytes, CancellationToken ct)
    {
        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_guardar", 15);
        cmd.Parameters.Add("@clave_empleado", SqlDbType.NVarChar, 20).Value = empleado;
        cmd.Parameters.Add("@huella", SqlDbType.VarBinary, -1).Value = templateBytes;
        if (Convert.ToInt32(await cmd.ExecuteScalarAsync(ct) ?? 0) == 0)
            throw new HardwareNotFoundException($"El empleado '{empleado}' no existe.");
    }

    private async Task<List<EntradaPadron>> ConsultarPadronBdAsync(CancellationToken ct)
    {
        // Se reutilizan los byte[] sin cambio para que el lector aproveche su
        // cache de plantillas ya deserializadas.
        var previo = new Dictionary<string, EntradaPadron>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _padron) previo[p.Clave] = p;

        var lista = new List<EntradaPadron>();
        await using var cn = await AbrirConexionAsync(ct);
        await using var cmd = Sp(cn, "huella_padron", 60);
        await using var rd = await cmd.ExecuteReaderAsync(ct);
        while (await rd.ReadAsync(ct))
        {
            if (rd.GetValue(3) is not byte[] { Length: > 0 } bytes) continue;
            var clave = Convert.ToString(rd.GetValue(0))?.Trim() ?? "";
            if (clave.Length == 0) continue;
            if (previo.TryGetValue(clave, out var ant) && ant.Bytes.AsSpan().SequenceEqual(bytes))
                bytes = ant.Bytes;
            lista.Add(new EntradaPadron(
                clave,
                rd.IsDBNull(1) ? "" : rd.GetString(1).Trim(),
                rd.IsDBNull(2) ? 0 : Convert.ToInt32(rd.GetValue(2)),
                bytes));
        }
        return lista;
    }

    private async Task<SqlConnection> AbrirConexionAsync(CancellationToken ct)
    {
        try
        {
            var cn = new SqlConnection(_connString);
            await cn.OpenAsync(ct);
            return cn;
        }
        catch (Exception ex) when (ex is SqlException or TimeoutException or InvalidOperationException or ArgumentException)
        {
            throw new HardwareDisconnectedException($"No se pudo conectar a la base de datos: {ex.Message}");
        }
    }

    // -----------------------------------------------------------------
    // Cache del padron (memoria + archivo JSON base64)
    // -----------------------------------------------------------------
    private async Task<List<EntradaPadron>> PadronAsync(bool forzar, CancellationToken ct)
    {
        if (!forzar && _padron.Count > 0 && DateTime.UtcNow - _padronCargadoUtc < _cacheHuellas)
            return _padron;

        // Serializa las recargas: quien llega segundo reutiliza el resultado.
        await _cacheLoadLock.WaitAsync(ct);
        try
        {
            if (!forzar && _padron.Count > 0 && DateTime.UtcNow - _padronCargadoUtc < _cacheHuellas)
                return _padron;

            try
            {
                var padron = await ConsultarPadronBdAsync(ct);
                _padron = padron;
                _padronCargadoUtc = DateTime.UtcNow;
                _ = PersistirCacheArchivoAsync();
                _logger.LogInformation("Padron de huellas recargado: {N} plantillas.", padron.Count);
                return padron;
            }
            catch (Exception ex) when (ex is SqlException or TimeoutException or HardwareException)
            {
                _logger.LogWarning("Base de datos inalcanzable para padron de huellas: {Msg}. Usando cache local.", ex.Message);
            }

            if (_padron.Count > 0) return _padron; // memoria vieja sigue siendo util

            var desdeArchivo = await LeerCacheArchivoAsync();
            if (desdeArchivo.Count > 0)
            {
                _padron = desdeArchivo;
                // Se marca como recien cargado para no golpear la WAN caida en cada
                // peticion; el TTL normal reintentara la BD despues.
                _padronCargadoUtc = DateTime.UtcNow;
                return desdeArchivo;
            }

            throw new HardwareDisconnectedException(
                "Sin padron de huellas: la base de datos no responde y no hay cache local.");
        }
        finally
        {
            _cacheLoadLock.Release();
        }
    }

    private async Task PersistirCacheArchivoAsync()
    {
        // Escritura atomica (tmp + Move) para no dejar el JSON truncado.
        await _cacheSaveLock.WaitAsync();
        try
        {
            var archivo = new CacheArchivo(DateTime.UtcNow,
                _padron.Select(p => new EntradaArchivo(p.Clave, p.Nombre, p.Sucursal, Convert.ToBase64String(p.Bytes))).ToList());

            var dir = Path.GetDirectoryName(_archivoCacheLocal);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _archivoCacheLocal + ".tmp";
            await File.WriteAllTextAsync(tmp, JsonSerializer.Serialize(archivo));
            File.Move(tmp, _archivoCacheLocal, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo persistir cache de huellas en {Ruta}: {Msg}", _archivoCacheLocal, ex.Message);
        }
        finally
        {
            _cacheSaveLock.Release();
        }
    }

    private async Task<List<EntradaPadron>> LeerCacheArchivoAsync()
    {
        var lista = new List<EntradaPadron>();
        try
        {
            if (!File.Exists(_archivoCacheLocal)) return lista;
            var archivo = JsonSerializer.Deserialize<CacheArchivo>(await File.ReadAllTextAsync(_archivoCacheLocal));
            foreach (var e in archivo?.Padron ?? new())
            {
                try
                {
                    var bytes = Convert.FromBase64String(e.Huella);
                    if (bytes.Length > 0) lista.Add(new EntradaPadron(e.Clave, e.Nombre, e.Sucursal, bytes));
                }
                catch (FormatException) { /* entrada corrupta: se omite */ }
            }
        }
        catch (Exception ex)
        {
            // Incluye el formato anterior del archivo: se ignora y se rehace al conectar.
            _logger.LogWarning("No se pudo leer cache de huellas {Ruta}: {Msg}", _archivoCacheLocal, ex.Message);
        }
        return lista;
    }
}
