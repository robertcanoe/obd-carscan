using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Telemetry;

namespace ObdCarScan.Service.Live;

public sealed record RecordingStatus(
    long Id, string Name, DateTimeOffset StartedAt, IReadOnlyList<RecordingChannel> Channels, int Markers);

/// <param name="Current">La grabación en marcha, o null.</param>
/// <param name="Reason">Por qué se ha detenido sola, si fue así.</param>
public sealed record RecordingEvent(RecordingStatus? Current, string? Reason);

/// <summary>
/// Graba lo que se lee en vivo (T-306). Sigue aunque se cierre la pestaña; se detiene sola a las 4 horas
/// o si la batería baja de 11,8 V durante un minuto, para no descargarla.
/// </summary>
public sealed class RecordingService(
    RecordingStore recordings, ScanStore scans, TelemetryService telemetry, DiagnosisSession session, ClientHub hub,
    LogStore log, TimeProvider time) : ITelemetrySink, IDisposable
{
    public static readonly TimeSpan MaximumDuration = TimeSpan.FromHours(4);

    /// <summary>Criterio propio y conservador, como el aviso de 12,0 V de la sección 7.2.</summary>
    public const double MinimumVolts = 11.8;

    private static readonly TimeSpan LowVoltageGrace = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(1);

    /// <summary>Una muestra puede ser algo anterior al inicio; más que esto es que el reloj se ha atrasado.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(2);

    private sealed class Active(long id, string name, DateTimeOffset startedAt, IReadOnlyList<RecordingChannel> channels)
    {
        public long Id { get; } = id;
        public string Name { get; } = name;
        public DateTimeOffset StartedAt { get; } = startedAt;
        public IReadOnlyList<RecordingChannel> Channels { get; } = channels;
        public List<StoredSample> Buffer { get; } = [];
        public DateTimeOffset LastFlush { get; set; } = startedAt;
        public DateTimeOffset LastData { get; set; } = startedAt;
        public DateTimeOffset? LowSince { get; set; }
        public int Markers { get; set; }
    }

    private readonly Lock _gate = new();
    private volatile Active? _active;

    // Sin bloqueo: la telemetría los consulta con el suyo tomado.
    public bool KeepsReading => _active is not null;

    public IReadOnlyList<string> Required => _active?.Channels.Select(c => c.Parameter).ToList() ?? [];

    public RecordingStatus? Current
    {
        get
        {
            lock (_gate)
            {
                return Status();
            }
        }
    }

    /// <returns>El estado de la grabación nueva, o por qué no se puede.</returns>
    public (RecordingStatus? Status, string? Problem) Start(string? name, IReadOnlyList<string>? parameters)
    {
        // Antes de tomar el bloqueo propio: la telemetría tiene el suyo cuando pregunta a la grabación.
        var selection = telemetry.Selection;
        RecordingStatus status;
        lock (_gate)
        {
            if (_active is not null)
            {
                return (null, "Ya hay una grabación en marcha.");
            }

            var engine = session.VariantAt(KwpRequests.EngineAddress);
            if (engine is null || engine.IsImmature)
            {
                return (null, "Todavía no se ha identificado la DDE (o su variante no permite interpretar valores).");
            }

            if (session.Snapshot.State != ConnectionState.Connected)
            {
                return (null, "No hay conexión con el coche.");
            }

            var names = (parameters ?? selection).Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0)
            {
                return (null, "Elige antes qué grabar.");
            }

            if ((TelemetryService.Problem(engine, names) ?? TelemetryService.Problem(engine, [.. names, .. selection]))
                is { } problem)
            {
                return (null, problem);
            }

            var channels = names.Select(n => engine.Parameter(n)!)
                .Select(p => new RecordingChannel(p.Name, Diagnostics.Profile.Units.Display(p.Unit), CatalogService.Label(engine, p)))
                .ToList();
            var started = time.GetUtcNow();
            var label = string.IsNullOrWhiteSpace(name)
                ? $"Grabación {started.ToLocalTime():dd/MM/yyyy HH:mm}"
                : name.Trim()[..Math.Min(name.Trim().Length, 80)];
            if (session.IdentificationAt(KwpRequests.EngineAddress) is not { } identification)
            {
                return (null, "Todavía no se ha identificado la DDE.");
            }

            var vehicle = scans.WithEngine(identification, session.Vehicle?.Id);
            session.Recognize(vehicle);
            var id = recordings.Create(vehicle.Id, label, started, engine.Sgbd, channels);
            _active = new Active(id, label, started, channels);
            status = Status()!;
        }

        log.Audit("grabación iniciada", new { grabacion = status.Id, parametros = status.Channels.Count });
        hub.Publish("recording", new RecordingEvent(status, null));
        telemetry.Ensure();
        return (status, null);
    }

    public bool Stop(string? reason = null)
    {
        long id;
        lock (_gate)
        {
            if (_active is not { } active)
            {
                return false;
            }

            Flush(active);
            recordings.Stop(active.Id, time.GetUtcNow());
            id = active.Id;
            _active = null;
        }

        log.Audit("grabación terminada", new { grabacion = id, motivo = reason });
        hub.Publish("recording", new RecordingEvent(null, reason));
        return true;
    }

    /// <summary>Marca un momento (permitido también conduciendo).</summary>
    public bool Mark(string? label)
    {
        RecordingStatus status;
        lock (_gate)
        {
            if (_active is not { } active)
            {
                return false;
            }

            var text = string.IsNullOrWhiteSpace(label) ? "Marca" : label.Trim()[..Math.Min(label.Trim().Length, 120)];
            recordings.Mark(active.Id, Elapsed(active, time.GetUtcNow()), text);
            active.Markers++;
            status = Status()!;
        }

        hub.Publish("recording", new RecordingEvent(status, null));
        return true;
    }

    public void Sample(TelemetrySample sample)
    {
        string? stop = null;
        lock (_gate)
        {
            if (_active is not { } active)
            {
                return;
            }

            if (active.LastData - sample.At > ClockTolerance)
            {
                stop = "Ha cambiado la hora del ordenador: se detiene la grabación para no mezclar tiempos.";
            }
            else if (sample.At - active.StartedAt > MaximumDuration)
            {
                stop = $"Se han alcanzado las {MaximumDuration.TotalHours:0} horas.";
            }
            else if (sample.At - active.LastData > SilenceLimit)
            {
                stop = "La centralita lleva 10 minutos sin contestar: se detiene la grabación.";
            }
            else if (sample.Problem is null && sample.Values.Count > 0)
            {
                active.LastData = sample.At;
                var values = active.Channels
                    .Select(c => sample.Values.TryGetValue(c.Parameter, out var v) ? (float)v : float.NaN)
                    .ToArray();
                active.Buffer.Add(new StoredSample(Elapsed(active, sample.At), values));
                stop = LowVoltage(active, sample.At);
            }

            if (sample.At - active.LastFlush >= FlushEvery)
            {
                Flush(active);
                active.LastFlush = sample.At;
            }
        }

        if (stop is not null)
        {
            Stop(stop);
        }
    }

    public void Dispose() => Stop("El programa se ha cerrado.");

    private string? LowVoltage(Active active, DateTimeOffset at)
    {
        if (session.Snapshot.Voltage is not { } volts || volts >= MinimumVolts)
        {
            active.LowSince = null;
            return null;
        }

        active.LowSince ??= at;
        return at - active.LowSince >= LowVoltageGrace
            ? "La batería lleva un minuto por debajo de 11,8 V: se detiene la grabación para no descargarla."
            : null;
    }

    private void Flush(Active active)
    {
        if (active.Buffer.Count == 0)
        {
            return;
        }

        recordings.Add(active.Id, active.Buffer);
        active.Buffer.Clear();
    }

    private static long Elapsed(Active active, DateTimeOffset at) =>
        Math.Max(0, (long)(at - active.StartedAt).TotalMilliseconds);

    private RecordingStatus? Status() => _active is { } a
        ? new RecordingStatus(a.Id, a.Name, a.StartedAt, a.Channels, a.Markers)
        : null;
}
