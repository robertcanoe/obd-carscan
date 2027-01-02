using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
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

    /// <summary>Parámetros que hay que leer para él aunque la interfaz no los pida.</summary>
    IReadOnlyList<string> Required => [];

    /// <summary>
    /// Cada lectura, y también cada intento fallido (con <see cref="TelemetrySample.Problem"/>): así
    /// puede aplicar límites de tiempo aunque no lleguen datos.
    /// </summary>
    void Sample(TelemetrySample sample);
}

/// <summary>
/// Lee en vivo del motor los parámetros elegidos (T-302). Añade siempre la tensión de la batería y la
/// velocidad, para las que se reservan huecos: con ellas se muestra el estado del coche, se activa el modo
/// de conducción y se bloquean operaciones.
/// </summary>
public sealed class TelemetryService(
    DiagnosisWorker worker, DiagnosisSession session, ClientHub hub, TimeProvider time)
{
    private const string JobKind = "telemetry";
    private static readonly TimeSpan MinimumPeriod = TimeSpan.FromMilliseconds(80);
    private static readonly TimeSpan Waiting = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();
    private readonly List<ITelemetrySink> _sinks = [];
    private IReadOnlyList<string> _selection = [];
    private TelemetryJob? _job;
    private int _paused;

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

    /// <summary>Deja de pedir datos hasta que se libere (mientras dura una escritura, sección 7.4).</summary>
    public IDisposable Pause()
    {
        Interlocked.Increment(ref _paused);
        return new Resume(this);
    }

    private sealed class Resume(TelemetryService service) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                Interlocked.Decrement(ref service._paused);
            }
        }
    }

    /// <summary>Elige lo que se lee.</summary>
    /// <returns>Null, o por qué no se puede.</returns>
    public string? Subscribe(IReadOnlyList<string>? names)
    {
        if (names is null || names.Any(n => n is null))
        {
            return "Falta decir qué valores se quieren leer.";
        }

        var wanted = names.Distinct(StringComparer.Ordinal).ToList();
        if (session.Engine is not { IsImmature: false } engine)
        {
            return NotIdentified(session.Model);
        }

        if ((Problem(session.Model, engine, wanted) ?? Problem(session.Model, engine, [.. wanted, .. Required()])) is { } problem)
        {
            return problem;
        }

        lock (_gate)
        {
            _selection = wanted;
        }

        Ensure();
        return null;
    }

    /// <summary>Por qué todavía no se pueden leer valores.</summary>
    public static string NotIdentified(CarModel model) => model.NeedsBmwData
        ? $"Todavía no se ha identificado {model.EngineName} (o su variante no permite interpretar valores)."
        : $"Todavía no se ha identificado {model.EngineName}.";

    /// <returns>Null, o por qué esos parámetros no se pueden leer juntos con esta variante.</returns>
    public static string? Problem(CarModel model, VariantData engine, IReadOnlyCollection<string> names)
    {
        var unknown = names.Where(n => engine.Parameter(n) is not { Size: > 0 }).Distinct(StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            return $"Parámetros desconocidos para {engine.Sgbd}: {string.Join(", ", unknown)}.";
        }

        var total = names.Union(Essential(model, engine), StringComparer.Ordinal).Count();
        return total > KwpRequests.MaxLiveParameters
            ? $"Como máximo {KwpRequests.MaxLiveParameters} parámetros a la vez, contando la tensión y la velocidad, " +
              "que se leen siempre."
            : null;
    }

    /// <summary>Se leen siempre que la variante los tenga.</summary>
    private static IEnumerable<string> Essential(CarModel model, VariantData engine) =>
        new[] { model.VoltageParameter, model.SpeedParameter }.Where(n => engine.Parameter(n) is { Size: > 0 });

    private IEnumerable<string> Required()
    {
        ITelemetrySink[] sinks;
        lock (_gate)
        {
            sinks = [.. _sinks];
        }

        return sinks.SelectMany(s => s.Required);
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

    /// <summary>Lo que se pide: primero la tensión y la velocidad, luego lo que se graba y lo que se mira.</summary>
    private IReadOnlyList<ParameterDefinition> Request(VariantData engine) =>
        Essential(session.Model, engine).Concat(Required()).Concat(Selection)
            .Distinct(StringComparer.Ordinal)
            .Select(engine.Parameter)
            .OfType<ParameterDefinition>()
            .Where(p => p.Size > 0)
            .Take(KwpRequests.MaxLiveParameters)
            .ToList();

    private void Emit(TelemetrySample sample, bool publish = true)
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

        if (publish)
        {
            hub.Publish("telemetry", sample);
        }
    }

    private sealed class TelemetryJob(TelemetryService service) : WorkerJob(JobKind, JobPriority.Telemetry)
    {
        private readonly Queue<DateTimeOffset> _recent = new();
        private string? _lastProblem;

        public bool Finished { get; private set; }

        public override bool Step()
        {
            if (!service.Wanted)
            {
                return Done();
            }

            var now = service.Now;
            if (Volatile.Read(ref service._paused) > 0)
            {
                NotBefore = now + Waiting;
                return false;
            }

            if (service.Source is not { } source)
            {
                Problem("No hay conexión con el cable.");
                NotBefore = now + Waiting;
                return false;
            }

            // Con el coche callado solo pregunta la sesión, cada vez menos: aquí no se insiste.
            if (!service.CarAnswers)
            {
                _recent.Clear();
                Problem("El coche no contesta.");
                NotBefore = now + Waiting;
                return false;
            }

            var engine = service.Engine;
            var request = engine is null or { IsImmature: true } ? null : service.Request(engine);
            if (request is null or { Count: 0 })
            {
                Problem(NotIdentified(service.Model));
                NotBefore = now + Waiting;
                return false;
            }

            // La fuente define la lista cuando cambia o tras un fallo; si no, solo la relee.
            var result = source.ReadEngineValues(request, define: false, once: true);
            if (!result.IsOk)
            {
                _recent.Clear();
                Problem(result.Problem ?? "No se han podido leer los valores.");
                NotBefore = now + Waiting;
                return false;
            }

            _lastProblem = null;
            var read = service.Now;
            if (_recent.Count > 0 && read < _recent.Peek())
            {
                _recent.Clear(); // El reloj se ha atrasado.
            }

            _recent.Enqueue(read);
            while (_recent.Count > 2 && read - _recent.Peek() > TimeSpan.FromSeconds(3))
            {
                _recent.Dequeue();
            }

            var rate = _recent.Count > 1 ? (_recent.Count - 1) / (read - _recent.Peek()).TotalSeconds : (double?)null;
            var values = result.Value!.ToDictionary(v => v.Parameter.Name, v => v.Value);
            service.Apply(result.Value!);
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

        /// <summary>Avisa a la interfaz de un problema una sola vez mientras no cambie.</summary>
        private void Problem(string problem)
        {
            var changed = problem != _lastProblem;
            _lastProblem = problem;
            service.Emit(new TelemetrySample(service.Now, new Dictionary<string, double>(), null, problem), changed);
        }

        private bool Done()
        {
            Finished = true;
            return true;
        }
    }

    private DateTimeOffset Now => time.GetUtcNow();

    private IDiagnosisSource? Source => session.Source;

    private bool CarAnswers => session.Snapshot.State == ConnectionState.Connected;

    private VariantData? Engine => session.Engine;

    private CarModel Model => session.Model;

    private void Apply(IReadOnlyList<LiveValue> values) => session.Apply(values);
}
