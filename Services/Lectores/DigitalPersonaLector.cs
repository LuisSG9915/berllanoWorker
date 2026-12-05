using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using berllanoWorker.Exceptions;
using berllanoWorker.Interfaces;
using DPFP;
using DPFP.Capture;
using DPFP.Error;
using DPFP.Processing;
using DPFP.Verification;

namespace berllanoWorker.Services.Lectores;

// Lector DigitalPersona U.are.U (One Touch SDK 1.6.1, runtime nativo de 32 bits).
// Las plantillas son DPFP.Template.Bytes crudos (lo que hay en la columna huella).
public sealed class DigitalPersonaLector : ILectorHuella
{
    private readonly ILogger<DigitalPersonaLector> _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile CancellationTokenSource? _ctsOperacion;

    // Deserializar una plantilla cuesta; se cachea por instancia de byte[] del padron.
    private readonly ConditionalWeakTable<byte[], Template> _templates = new();

    public DigitalPersonaLector(ILogger<DigitalPersonaLector> logger) => _logger = logger;

    public string Marca => "DigitalPersona";

    public EstadoLector ObtenerEstado()
    {
        var ocupado = _lock.CurrentCount == 0;
        try
        {
            var readers = new ReadersCollection();
            readers.Refresh();
            var n = readers.Count;
            return new EstadoLector(Marca, n > 0, ocupado,
                n > 0 ? $"{n} lector(es) conectado(s)" : "No hay lector conectado");
        }
        catch (Exception ex)
        {
            return new EstadoLector(Marca, false, ocupado, $"Controlador no disponible: {ex.Message}");
        }
    }

    public void CancelarOperacion()
    {
        try { _ctsOperacion?.Cancel(); } catch (ObjectDisposedException) { }
    }

    // ----------------------------------------------------------------- 1:1
    public Task<bool> VerificarAsync(byte[] plantilla, TimeSpan timeout, CancellationToken ct)
        => ExclusivoAsync(async tok =>
        {
            var template = Plantilla(plantilla)
                ?? throw new HardwareNotFoundException("La plantilla de huella esta corrupta.");

            var features = await CapturarAsync(DataPurpose.Verification, timeout, tok);
            if (features is null) return false;

            try
            {
                var result = new Verification.Result();
                new Verification().Verify(features, template, ref result);
                return result.Verified;
            }
            catch (Exception ex) when (EsFalloMotorSdk(ex)) { throw ErrorMotorSdk("verificacion", ex); }
        }, ct);

    // ----------------------------------------------------------------- 1:N
    public Task<ResultadoIdentificacion> IdentificarAsync(
        IReadOnlyList<PlantillaHuella> padron,
        TimeSpan timeout,
        CancellationToken ct,
        Func<CancellationToken, Task<IReadOnlyList<PlantillaHuella>?>>? padronRefrescado = null)
        => ExclusivoAsync(async tok =>
        {
            var features = await CapturarAsync(DataPurpose.Verification, timeout, tok);
            if (features is null) return new ResultadoIdentificacion(null, true);

            var clave = Comparar(features, padron);
            if (clave is null && padronRefrescado is not null)
            {
                var nuevo = await padronRefrescado(tok);
                if (nuevo is not null) clave = Comparar(features, nuevo);
            }
            return new ResultadoIdentificacion(clave, false);
        }, ct);

    // ----------------------------------------------------------- enrolamiento
    public Task<ResultadoEnrolamiento> EnrolarAsync(
        IReadOnlyList<PlantillaHuella> padronDuplicados,
        IProgress<ProgresoEnrolamiento>? progreso,
        TimeSpan timeoutPorMuestra,
        CancellationToken ct)
        => ExclusivoAsync(async tok =>
        {
            Enrollment enroller;
            try { enroller = new Enrollment(); }
            catch (Exception ex) when (EsFalloMotorSdk(ex)) { throw ErrorMotorSdk("enrolamiento", ex); }

            var requeridas = (int)enroller.FeaturesNeeded;
            int Hechas() => requeridas - (int)enroller.FeaturesNeeded;
            progreso?.Report(new ProgresoEnrolamiento(0, requeridas, "Coloque el dedo en el lector."));

            // Una sola sesion de captura para todas las muestras.
            await using var sesion = IniciarCaptura();
            var validado = false;
            const int maxIntentos = 10; // candado contra lecturas borrosas en bucle

            for (var intento = 1;
                 intento <= maxIntentos
                 && enroller.TemplateStatus is not (Enrollment.Status.Ready or Enrollment.Status.Failed);
                 intento++)
            {
                var sample = await sesion.SiguienteMuestraAsync(timeoutPorMuestra, tok);

                // Con la primera lectura buena se revisa que el dedo no sea de otra persona.
                if (!validado)
                {
                    var fv = Extraer(sample, DataPurpose.Verification);
                    if (fv is not null)
                    {
                        var dueno = Comparar(fv, padronDuplicados);
                        if (dueno is not null) return new ResultadoEnrolamiento(null, dueno);
                        validado = true;
                    }
                }

                var features = Extraer(sample, DataPurpose.Enrollment);
                if (features is null || !validado)
                {
                    progreso?.Report(new ProgresoEnrolamiento(Hechas(), requeridas,
                        "Lectura no valida, vuelva a colocar el dedo."));
                    continue;
                }

                try { enroller.AddFeatures(features); }
                catch (SDKException ex)
                {
                    _logger.LogWarning("Enrollment rechazo features (intento {N}): {Msg}", intento, ex.Message);
                    progreso?.Report(new ProgresoEnrolamiento(Hechas(), requeridas,
                        "Lectura rechazada, vuelva a colocar el dedo."));
                    continue;
                }
                catch (Exception ex) when (EsFalloMotorSdk(ex)) { throw ErrorMotorSdk("enrolamiento", ex); }

                progreso?.Report(new ProgresoEnrolamiento(Hechas(), requeridas,
                    "Lectura correcta. Retire el dedo y vuelva a colocarlo."));
            }

            if (enroller.TemplateStatus != Enrollment.Status.Ready || enroller.Template is null)
                throw new HardwareValidationException("No se pudo generar la huella, intente de nuevo.");

            return new ResultadoEnrolamiento(enroller.Template.Bytes, null);
        }, ct);

    // ---------------------------------------------------------------- comun
    private async Task<T> ExclusivoAsync<T>(Func<CancellationToken, Task<T>> operacion, CancellationToken ct)
    {
        if (!await _lock.WaitAsync(0, ct))
            throw new HardwareBusyException("El lector de huellas esta ocupado por otra operacion.");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _ctsOperacion = cts;
        try
        {
            return await operacion(cts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Cancelada con CancelarOperacion() (no por el cliente HTTP).
            throw new HardwareTimeoutException("Lectura cancelada.");
        }
        finally
        {
            _ctsOperacion = null;
            _lock.Release();
        }
    }

    private async Task<FeatureSet?> CapturarAsync(DataPurpose purpose, TimeSpan timeout, CancellationToken ct)
    {
        Sample sample;
        // La sesion se libera antes de comparar para no retener el lector.
        await using (var sesion = IniciarCaptura())
            sample = await sesion.SiguienteMuestraAsync(timeout, ct);
        return Extraer(sample, purpose);
    }

    private string? Comparar(FeatureSet features, IReadOnlyList<PlantillaHuella> padron)
    {
        try
        {
            var verificador = new Verification();
            foreach (var p in padron)
            {
                var template = Plantilla(p.Bytes);
                if (template is null) continue; // plantilla corrupta: se omite
                var result = new Verification.Result();
                verificador.Verify(features, template, ref result);
                if (result.Verified) return p.Clave;
            }
            return null;
        }
        catch (Exception ex) when (EsFalloMotorSdk(ex)) { throw ErrorMotorSdk("verificacion 1:N", ex); }
    }

    private Template? Plantilla(byte[] bytes)
    {
        if (_templates.TryGetValue(bytes, out var t)) return t;
        try
        {
            using var ms = new MemoryStream(bytes);
            t = new Template(ms);
            _templates.AddOrUpdate(bytes, t);
            return t;
        }
        catch { return null; }
    }

    private static FeatureSet? Extraer(Sample sample, DataPurpose purpose)
    {
        var feedback = CaptureFeedback.None;
        FeatureSet? features;
        try
        {
            // Los constructores tambien hacen P/Invoke al motor nativo.
            var extractor = new FeatureExtraction();
            var fset = new FeatureSet();
            extractor.CreateFeatureSet(sample, purpose, ref feedback, ref fset);
            features = fset;
        }
        catch (Exception ex) when (EsFalloMotorSdk(ex)) { throw ErrorMotorSdk("extraccion de caracteristicas", ex); }
        return feedback == CaptureFeedback.Good ? features : null;
    }

    // Fallos del motor nativo DPFP (DLLs no instaladas o SDKException del engine).
    private static bool EsFalloMotorSdk(Exception ex)
        => ex is DllNotFoundException or TypeLoadException or BadImageFormatException
            or EntryPointNotFoundException or SDKException;

    private static HardwareDisconnectedException ErrorMotorSdk(string operacion, Exception ex)
        => new($"El motor de biometria ({operacion}) no esta disponible en este equipo: {ex.Message}");

    private CapturaSesion IniciarCaptura()
    {
        try
        {
            return new CapturaSesion(_logger);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("No se pudo iniciar captura de huella: {Tipo}: {Msg}", ex.GetType().Name, ex.Message);
            throw new HardwareDisconnectedException($"No se pudo abrir el lector de huellas: {ex.Message}");
        }
    }

    // Sesion de captura: UNA instancia de DPFP.Capture.Capture por operacion.
    // El SDK 1.6.1 entrega los eventos de dedo por la cola de mensajes de Windows
    // del hilo que lo crea; por eso vive en un hilo STA que bombea mensajes y cada
    // muestra se puentea a un Channel<Sample> para esperarla de forma asincrona.
    private sealed class CapturaSesion : IAsyncDisposable
    {
        private readonly ILogger _logger;
        private readonly Channel<MuestraCapturada> _canal = Channel.CreateUnbounded<MuestraCapturada>();
        private readonly Thread _pump;
        private readonly ManualResetEventSlim _ready = new();
        private volatile bool _stopPump;
        private Exception? _startError;
        private HardwareException? _error;

        private sealed record MuestraCapturada(Sample? Sample, HardwareException? Error);

        public CapturaSesion(ILogger logger)
        {
            _logger = logger;
            _pump = new Thread(PumpLoop) { IsBackground = true, Name = "dpfp-capture" };
            _pump.SetApartmentState(ApartmentState.STA);
            _pump.Start();
            _ready.Wait();
            if (_startError is not null) throw _startError;
        }

        private void PumpLoop()
        {
            Capture? capture = null;
            try
            {
                // Con Priority.Normal DpHost retiene las muestras y los eventos de dedo
                // nunca llegan; High es la unica que entrega OnComplete en este runtime.
                var serial = ResolverSerialLector();
                capture = serial is not null
                    ? new Capture(serial, Priority.High)
                    : new Capture(Priority.High);
                capture.EventHandler = new Handler(this);
                capture.StartCapture();
                _ready.Set();

                while (!_stopPump)
                {
                    while (NativeMethods.PeekMessage(out var msg, IntPtr.Zero, 0, 0, NativeMethods.PM_REMOVE))
                    {
                        NativeMethods.TranslateMessage(ref msg);
                        NativeMethods.DispatchMessage(ref msg);
                    }
                    Thread.Sleep(3);
                }
            }
            catch (Exception ex)
            {
                _startError = ex;
                _ready.Set();
            }

            // Limpieza en el MISMO hilo que creo el Capture.
            try { capture?.StopCapture(); } catch { }
            try { if (capture is not null) capture.EventHandler = null; } catch { }
            try { capture?.Dispose(); } catch { }
        }

        private string? ResolverSerialLector()
        {
            try
            {
                var readers = new ReadersCollection();
                readers.Refresh();
                foreach (var desc in readers.Values)
                {
                    if (!string.IsNullOrWhiteSpace(desc?.SerialNumber))
                        return desc.SerialNumber;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("No se pudo enumerar lectores DPFP: {Msg}", ex.Message);
            }
            return null;
        }

        public async Task<Sample> SiguienteMuestraAsync(TimeSpan timeout, CancellationToken ct)
        {
            if (_error is not null) throw _error;

            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

            MuestraCapturada item;
            try
            {
                item = await _canal.Reader.ReadAsync(linkedCts.Token);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException)
            {
                throw new HardwareTimeoutException(
                    $"No se detecto huella en {timeout.TotalSeconds:0} segundos.");
            }

            if (item.Error is not null) throw item.Error;

            // Muestras encoladas de la misma pulsacion: se drenan.
            while (_canal.Reader.TryRead(out _)) { }

            return item.Sample!;
        }

        public ValueTask DisposeAsync()
        {
            _stopPump = true;
            try { _pump.Join(TimeSpan.FromSeconds(5)); } catch { }
            _canal.Writer.TryComplete();
            return ValueTask.CompletedTask;
        }

        private void ReportarMuestra(Sample sample)
        {
            if (_error is null)
                _canal.Writer.TryWrite(new MuestraCapturada(sample, null));
        }

        private void ReportarError(HardwareException error)
        {
            _error ??= error;
            _canal.Writer.TryWrite(new MuestraCapturada(null, error));
        }

        private sealed class Handler : DPFP.Capture.EventHandler
        {
            private readonly CapturaSesion _sesion;
            public Handler(CapturaSesion sesion) => _sesion = sesion;

            public void OnComplete(object capture, string readerSerialNumber, Sample sample)
            {
                _sesion._logger.LogInformation("[DPFP] OnComplete reader={Serial}", readerSerialNumber);
                _sesion.ReportarMuestra(sample);
            }

            public void OnReaderDisconnect(object capture, string readerSerialNumber)
            {
                _sesion._logger.LogWarning("[DPFP] OnReaderDisconnect reader={Serial}", readerSerialNumber);
                _sesion.ReportarError(new HardwareDisconnectedException(
                    "El lector de huellas se desconecto durante la captura."));
            }

            public void OnFingerGone(object capture, string readerSerialNumber) { }
            public void OnFingerTouch(object capture, string readerSerialNumber) { }
            public void OnReaderConnect(object capture, string readerSerialNumber) { }
            public void OnSampleQuality(object capture, string readerSerialNumber, CaptureFeedback feedback) { }
        }

        private static class NativeMethods
        {
            public const uint PM_REMOVE = 0x0001;

            [StructLayout(LayoutKind.Sequential)]
            public struct MSG
            {
                public IntPtr hwnd;
                public IntPtr message;
                public IntPtr wParam;
                public IntPtr lParam;
                public uint time;
                public int pt_x;
                public int pt_y;
            }

            [DllImport("user32.dll")]
            public static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd,
                uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

            [DllImport("user32.dll")]
            public static extern bool TranslateMessage(ref MSG lpMsg);

            [DllImport("user32.dll")]
            public static extern IntPtr DispatchMessage(ref MSG lpMsg);
        }
    }
}
