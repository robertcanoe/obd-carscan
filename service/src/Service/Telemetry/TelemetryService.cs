using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Telemetry;

/// <param name="Values">Nombre del parámetro → valor físico.</param>
/// <param name="Rate">Lecturas por segundo medidas (null hasta tener dos).</param>
public sealed record TelemetrySample(
    DateTimeOffset At, IReadOnlyDictionary<string, double> Values, double? Rate, string? Problem);

/// <summary>Quien quiere las muestras además de la interfaz (la grabación).</summary>
public interface ITelemetrySink
{
    /// <summary>Si hay que seguir leyendo aunque no quede nadie mirando.</summary>
    bool KeepsReading { get; }

    void Sample(TelemetrySample sample);
}

/// <summary>
/// Lee en vivo de la DDE los parámetros elegidos (T-302). Añade siempre, si caben, la tensión de la
/// batería y la velocidad: con ellas se muestra el estado del coche y se bloquean operaciones.
/// </summary>
public sealed class TelemetryService(
    DiagnosisWorker worker, DiagnosisSession session, ClientHub hub, TimeProvider time)
{
    public const string VoltageName = "IUBAT2";

    public const string SpeedName = "OBD_PID0D_VehV_vSens";

    private const string JobKind = "telemetry";
    private static readonly TimeSpan MinimumPeriod = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan Waiting = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();
    private readonly List<ITelemetrySink> _sinks = [];
    private IReadOnlyList<string> _selection = [];
    private TelemetryJob? _job;

    public IReadOnlyList<string> Selection
    {
        get
        {
            lock (_gate)
            {
                return _selection;
            }
        }
    }

    public void AddSink(ITelemetrySink sink)
    {
        lock (_gate)
        {
            _sinks.Add(sink);
        }
    }

    public bool KeepsReading
    {
        get
        {
            lock (_gate)
            {
                return _sinks.Any(s => s.KeepsReading);
            }
        }
    }

    /// <summary>Elige lo que se lee.</summary>
    /// <returns>Null, o por qué no se puede.</returns>
    public string? Subscribe(IReadOnlyList<string> names)
    {
        var wanted = names.Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count > KwpRequests.MaxLiveParameters)
        {
            return $"Como máximo {KwpRequests.MaxLiveParameters} parámetros a la vez.";
        }

        var engine = session.VariantAt(KwpRequests.EngineAddress);
        if (engine is null || engine.IsImmature)
        {
            return "Todavía no se ha identificado la DDE (o su variante no permite interpretar valores).";
        }

        var unknown = wanted.Where(n => engine.Parameter(n) is not { Size: > 0 }).ToList();
        if (unknown.Count > 0)
        {
            return $"Parámetros desconocidos para {engine.Sgbd}: {string.Join(", ", unknown)}.";
        }

        lock (_gate)
        {
            _selection = wanted;
        }

        Ensure();
        return null;
    }

    public void Unsubscribe()
    {
        lock (_gate)
        {
            _selection = [];
        }
    }

    /// <summary>Deja de leer salvo que haya una grabación en marcha.</summary>
    public void ClientsGone()
    {
        if (!KeepsReading)
        {
            Unsubscribe();
        }
    }

    /// <summary>Arranca el trabajo si hace falta.</summary>
    public void Ensure()
    {
        lock (_gate)
        {
            if (_job is { Finished: false } || (_selection.Count == 0 && !_sinks.Any(s => s.KeepsReading)))
            {
                return;
            }

            _job = new TelemetryJob(this);
            worker.Post(_job);
        }
    }

    private bool Wanted
    {
        get
        {
            lock (_gate)
            {
                return _selection.Count > 0 || _sinks.Any(s => s.KeepsReading);
            }
        }
    }

    private IReadOnlyList<ParameterDefinition> Request(VariantData engine)
    {
        var list = Selection.Select(engine.Parameter).OfType<ParameterDefinition>().Where(p => p.Size > 0).ToList();
        foreach (var extra in new[] { VoltageName, SpeedName })
        {
            if (list.Count < KwpRequests.MaxLiveParameters && list.All(p => p.Name != extra)
                && engine.Parameter(extra) is { Size: > 0 } parameter)
            {
                list.Add(parameter);
            }
        }

        return list;
    }

    private void Emit(TelemetrySample sample)
    {
        ITelemetrySink[] sinks;
        lock (_gate)
        {
            sinks = [.. _sinks];
        }

        foreach (var sink in sinks)
        {
            sink.Sample(sample);
        }

        hub.Publish("telemetry", sample);
    }

    private sealed class TelemetryJob(TelemetryService service) : WorkerJob(JobKind, JobPriority.Telemetry)
    {
        private readonly Queue<DateTimeOffset> _recent = new();
        private IDiagnosisSource? _source;
        private string _defined = "";
        private string? _lastProblem;

        public bool Finished { get; private set; }

        public override bool Step()
        {
            if (!service.Wanted)
            {
                return Done();
            }

            var now = service.Now;
            if (service.Source is not { } source)
            {
                Problem("No hay conexión con el cable.");
                _source = null;
                NotBefore = now + Waiting;
                return false;
            }

            var engine = service.Engine;
            var request = engine is null or { IsImmature: true } ? null : service.Request(engine);
            if (request is null or { Count: 0 })
            {
                Problem("No hay una DDE identificada que permita leer valores.");
                NotBefore = now + Waiting;
                return false;
            }

            var signature = string.Join(',', request.Select(p => p.Id));
            var define = source != _source || signature != _defined;
            var result = source.ReadEngineValues(request, define);
            if (!result.IsOk)
            {
                // La lista se vuelve a definir: el rechazo típico es que la centralita la ha perdido.
                _source = null;
                _recent.Clear();
                Problem(result.Problem ?? "No se han podido leer los valores.");
                NotBefore = now + Waiting;
                return false;
            }

            _source = source;
            _defined = signature;
            _lastProblem = null;
            var read = service.Now;
            _recent.Enqueue(read);
            while (_recent.Count > 2 && read - _recent.Peek() > TimeSpan.FromSeconds(3))
            {
                _recent.Dequeue();
            }

            var rate = _recent.Count > 1 ? (_recent.Count - 1) / (read - _recent.Peek()).TotalSeconds : (double?)null;
            var values = result.Value!.ToDictionary(v => v.Parameter.Name, v => v.Value);
            foreach (var value in result.Value!)
            {
                if (value.Parameter.Name == VoltageName)
                {
                    service.SetVoltage(DiagnosisSession.Volts(value));
                }
                else if (value.Parameter.Name == SpeedName)
                {
                    service.SetSpeed(value.Value);
                }
            }

            service.Emit(new TelemetrySample(read, values, rate, null));
            NotBefore = now + MinimumPeriod;
            return false;
        }

        public override void Cancelled() => Done();

        public override void Failed(Exception error)
        {
            Problem($"Error interno: {error.Message}");
            Done();
        }

        /// <summary>Avisa de un problema una sola vez mientras no cambie.</summary>
        private void Problem(string problem)
        {
            if (problem == _lastProblem)
            {
                return;
            }

            _lastProblem = problem;
            service.Emit(new TelemetrySample(service.Now, new Dictionary<string, double>(), null, problem));
        }

        private bool Done()
        {
            Finished = true;
            return true;
        }
    }

    private DateTimeOffset Now => time.GetUtcNow();

    private IDiagnosisSource? Source => session.Source;

    private VariantData? Engine => session.VariantAt(KwpRequests.EngineAddress);

    private void SetVoltage(double volts) => session.SetVoltage(volts);

    private void SetSpeed(double speed) => session.SetSpeed(speed);
}
