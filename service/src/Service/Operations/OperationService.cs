using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Scans;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Settings;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Telemetry;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Operations;

/// <summary>
/// Marco de las escrituras (T-501, sección 7.4): preparar y ejecutar por separado. Preparar comprueba las
/// condiciones y guarda la copia previa; ejecutar envía una sola petición, una sola vez, y relee. Hoy la única
/// operación es borrar averías (T-502).
/// </summary>
/// <remarks>
/// Ninguna condición se da por buena por falta de datos: lo que no se puede leer, contrastar o reconocer bloquea la
/// operación.
/// </remarks>
public sealed class OperationService
{
    public const string ClearFaults = "clear-faults";

    private const string ClearFaultsTitle = "Borrar averías";

    private const string ClearEffect =
        "Borra la memoria de averías de esta centralita, con los datos que guardó al aparecer cada una, y reinicia " +
        "los monitores de emisiones. No se puede deshacer: solo queda la copia que se guarda antes. Las averías cuya " +
        "causa siga presente volverán a aparecer.";

    private static readonly IReadOnlyList<OperationConfirmation> ClearConfirmations =
    [
        new("ignition", "El contacto está puesto y el motor parado."),
        new("parked", "El coche está detenido, con el freno de mano puesto."),
        new("charger", "El cargador o la fuente está conectado a la batería y encendido."),
    ];

    private static readonly OperationConfirmation FirstOnImportantModule = new("first",
        "Es el primer borrado en este coche y este módulo hace falta para circular. Ninguno de confort tiene averías con las " +
        "que probar antes, y acepto empezar por este.");

    private readonly DiagnosisWorker _worker;
    private readonly DiagnosisSession _session;
    private readonly ScanService _scans;
    private readonly ScanStore _store;
    private readonly ProfileManager _profile;
    private readonly TelemetryService _telemetry;
    private readonly DiagnosisViews _views;
    private readonly CatalogService _catalog;
    private readonly OperationPolicy _policy;
    private readonly Milestones _milestones;
    private readonly OperationLog _operations;
    private readonly ClientHub _hub;
    private readonly LogStore _log;
    private readonly ServiceOptions _options;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private OperationJob? _job;
    private Pending? _pending;

    public OperationService(
        DiagnosisWorker worker, DiagnosisSession session, ScanService scans, ScanStore store, ProfileManager profile,
        TelemetryService telemetry, DiagnosisViews views, CatalogService catalog, OperationPolicy policy,
        Milestones milestones, OperationLog operations, ClientHub hub, LogStore log, ServiceOptions options, TimeProvider time)
    {
        _worker = worker;
        _session = session;
        _scans = scans;
        _store = store;
        _profile = profile;
        _telemetry = telemetry;
        _views = views;
        _catalog = catalog;
        _policy = policy;
        _milestones = milestones;
        _operations = operations;
        _hub = hub;
        _log = log;
        _options = options;
        _time = time;
    }

    /// <summary>Lo preparado, a la espera de la confirmación.</summary>
    /// <param name="Source">La conexión con la que se preparó: si se vuelve a conectar, no vale.</param>
    /// <param name="Copy">El módulo tal como se leyó y guardó antes de borrar.</param>
    private sealed record Pending(
        string Key, DateTimeOffset ExpiresAt, IDiagnosisSource Source, string Vin, ModuleScan Copy, long CopyScanId,
        IReadOnlyList<OperationFault> Faults, IReadOnlyList<OperationConfirmation> Confirmations)
    {
        public byte Address => Copy.Address;
    }

    public bool Busy
    {
        get
        {
            lock (_gate)
            {
                return _job is not null;
            }
        }
    }

    /// <summary>Lo que se puede hacer con un módulo. Vacío si la operación no existe para él.</summary>
    public IReadOnlyList<OperationAvailability> Available(byte address)
    {
        if (!Offered(address))
        {
            return [];
        }

        var reason = Unavailable(address);
        return [new(ClearFaults, ClearFaultsTitle, (int)OperationClass.ServiceWrite, reason is null, reason)];
    }

    /// <summary>Cómo acabó el último borrado de un módulo en este coche.</summary>
    public LastOperation? Last(byte address) =>
        (_session.Vehicle ?? _store.CurrentVehicle()) is { } vehicle ? _operations.Last(address, vehicle.Id) : null;

    /// <summary>
    /// Al arrancar: lo que se envió y no llegó a terminar porque el programa se cerró queda como desconocido, y se dice.
    /// </summary>
    public void CloseInterrupted()
    {
        foreach (var module in _operations.CloseInterrupted())
        {
            _log.Audit("borrado de averías interrumpido", new { modulo = module, motivo = "el programa se cerró" });
        }
    }

    /// <summary>Comprueba las condiciones, guarda la copia previa y devuelve la clave de un solo uso.</summary>
    public Task<PreparedOperation> Prepare(string operation, byte address)
    {
        if (operation != ClearFaults)
        {
            throw Refuse("Operación desconocida.");
        }

        if (!Offered(address))
        {
            throw Refuse("Esta operación no está disponible en este módulo.");
        }

        if (Unavailable(address) is { } reason)
        {
            throw Refuse(reason);
        }

        lock (_gate)
        {
            CheckIdle();
            _pending = null;
            var job = new PrepareJob(this, address);
            _job = job;
            _worker.Post(job);
            return job.Completion;
        }
    }

    /// <summary>Ejecuta lo preparado. La clave vale una vez.</summary>
    public Task<OperationResult> Execute(ExecuteRequest request)
    {
        lock (_gate)
        {
            var pending = _pending;
            if (pending is null || !SameKey(pending.Key, request.Key))
            {
                throw Refuse("La preparación no existe o ya se usó. Vuelve a empezar.");
            }

            if (_time.GetUtcNow() > pending.ExpiresAt || !Offered(pending.Address))
            {
                _pending = null;
                throw Refuse("La preparación ha caducado. Vuelve a empezar.");
            }

            // Un error al confirmar no gasta la clave: todavía no se ha enviado nada.
            if (pending.Confirmations.Any(c => request.Confirmations?.Contains(c.Id) != true))
            {
                throw new OperationInputException("Marca todas las casillas.");
            }

            var name = E90Modules.Find(pending.Address).ShortName;
            if (!string.Equals(request.TypedName?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            {
                throw new OperationInputException($"Escribe {name} para confirmar.");
            }

            CheckIdle();
            _pending = null;
            var job = new ExecuteJob(this, pending);
            _job = job;
            _worker.Post(job);
            return job.Completion;
        }
    }

    /// <summary>Descarta lo preparado y detiene lo que todavía no se haya enviado.</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _pending = null;
            if (_job is { } job)
            {
                _worker.Cancel(j => j == job);
            }
        }
    }

    /// <summary>
    /// Si la operación existe para este módulo. Antes del hito 2 las escrituras están ocultas; con el simulador
    /// no hay coche que comprobar.
    /// </summary>
    private bool Offered(byte address) =>
        (_options.Simulate || _milestones.Hito2((_session.Vehicle ?? _store.CurrentVehicle())?.Vin)?.Passed == true)
        && HardLimits.Writable.Contains(address)
        && _policy.Document.Rules.Any(r => r.Class == OperationClass.ServiceWrite
            && r.Matches(KwpRequests.ClearFaults) && r.Addresses?.Contains(address) == true);

    private string? Unavailable(byte address)
    {
        if (!_options.Simulate && !_milestones.ChargerAvailable)
        {
            return "Antes confirma en Ajustes que tienes un cargador o fuente para el coche.";
        }

        if (_session.Snapshot.State != ConnectionState.Connected)
        {
            return "El coche no está conectado.";
        }

        if (_session.Motion == Motion.Moving)
        {
            return "El coche se está moviendo.";
        }

        if (_session.Vehicle?.Vin is not { } vin)
        {
            return "Escanea antes el coche: sin leer su bastidor no se sabe cuál es.";
        }

        if (EngineProblem() is { } engine)
        {
            return engine;
        }

        if (!_options.Simulate && CarProblem(vin, address) is { } car)
        {
            return car;
        }

        var decision = _policy.Check(address, KwpRequests.ClearFaults, Addressing.Physical, _session.VariantAt(address));
        if (!decision.Allowed)
        {
            return decision.Reason;
        }

        var faults = _store.LatestReads(_session.Vehicle.Id)
            .FirstOrDefault(r => r.Module.Address == address)?.Module.Faults;
        return faults switch
        {
            null => "Primero lee las averías de este módulo.",
            { Count: 0 } => "No hay averías que borrar.",
            _ => null,
        };
    }

    /// <summary>
    /// Que el motor y el coche están parados y la batería aguanta lo dice la DDE: si sus tablas no son las comprobadas, o le
    /// falta algún dato, no se sabe.
    /// </summary>
    private string? EngineProblem()
    {
        if (_session.VariantAt(KwpRequests.EngineAddress) is not { IsImmature: false } engine)
        {
            return "La DDE no está identificada: no se puede comprobar si el motor está parado ni la batería.";
        }

        if (!_policy.IsDocumented(engine))
        {
            return $"Las tablas de la DDE ({engine.Sgbd}) no son las que se comprobaron: no se puede saber con ellas si el " +
                "motor está parado ni la batería.";
        }

        var missing = CarState.Parameters.Where(p => engine.Parameter(p) is not { Size: > 0 }).ToList();
        return missing.Count == 0
            ? null
            : $"La DDE no tiene los valores con los que se comprueba que se puede escribir: {string.Join(", ", missing)}.";
    }

    /// <summary>Lo que tiene que haberse comprobado antes en este mismo coche.</summary>
    private string? CarProblem(string vin, byte address)
    {
        var engine = _session.VariantAt(KwpRequests.EngineAddress)!;
        var validated = _catalog.Validated(vin, engine.Sgbd);
        var pending = CarState.Validated.Where(p => !validated.ContainsKey(p))
            .Select(p => CatalogService.Label(engine, engine.Parameter(p)!)).ToList();
        if (pending.Count > 0)
        {
            return $"Falta contrastar en este coche, en «En vivo»: {string.Join(", ", pending)}. De esos valores depende " +
                "saber que está parado y con batería.";
        }

        return FirstOnImportant(vin, address) && ComfortWithFaults() is { Count: > 0 } better
            ? $"Es el primer borrado en este coche: empieza por {string.Join(" o ", better)}, que no afecta a la marcha. Este " +
                "se habilita cuando uno haya salido bien."
            : null;
    }

    /// <summary>Si sería el primer borrado en ese coche y en un módulo que hace falta para circular.</summary>
    private bool FirstOnImportant(string vin, byte address) =>
        !_options.Simulate && _milestones.Hito3(vin) is null && !HardLimits.Comfort.Contains(address);

    /// <summary>Los módulos de confort con averías que se podrían borrar: si hay alguno, se empieza por él.</summary>
    private List<string> ComfortWithFaults() => _store.LatestReads(_session.Vehicle!.Id)
        .Where(r => HardLimits.Comfort.Contains(r.Module.Address) && r.Module.Faults is { Count: > 0 }
            && _policy.Check(r.Module.Address, KwpRequests.ClearFaults, Addressing.Physical,
                _session.VariantAt(r.Module.Address)).Allowed)
        .Select(r => E90Modules.Find(r.Module.Address).ShortName)
        .ToList();

    private void CheckIdle()
    {
        if (_job is not null)
        {
            throw Refuse("Ya hay otra operación en curso.");
        }

        if (_scans.Running)
        {
            throw Refuse("Espera a que termine el escaneo.");
        }
    }

    private OperationRefusedException Refuse(string reason)
    {
        _log.Audit("operación rechazada", new { motivo = reason });
        return new OperationRefusedException(reason);
    }

    private static bool SameKey(string expected, string? given) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(given ?? ""));

    /// <summary>Lo que dice la DDE ahora del estado del coche.</summary>
    private (CarState? State, string? Problem) ReadState(IDiagnosisSource source)
    {
        if (EngineProblem() is { } problem)
        {
            return (null, problem);
        }

        var engine = _session.VariantAt(KwpRequests.EngineAddress)!;
        var values = source.ReadEngineValues([.. CarState.Parameters.Select(p => engine.Parameter(p)!)], define: false);
        if (!values.IsOk)
        {
            return (null, $"No se han podido leer la tensión, la velocidad y el motor: {values.Problem}");
        }

        _session.Apply(values.Value!);
        return (CarState.From(values.Value!), null);
    }

    /// <summary>Relee un módulo como un reintento de escaneo, petición a petición, y lo guarda.</summary>
    private sealed class ModuleReread(OperationService service, IDiagnosisSource source, string vin, byte address)
    {
        private readonly Scanner _scanner = new(source, service._profile.Store, service._time);
        private IEnumerator<ScanProgress>? _steps;

        /// <summary>Null si no se ha podido guardar.</summary>
        public long? ScanId { get; private set; }

        public ModuleScan? Module { get; private set; }

        /// <returns>True cuando ha terminado.</returns>
        public bool Step()
        {
            _steps ??= _scanner.Run(_ => [], only: [address]).GetEnumerator();
            if (_steps.MoveNext())
            {
                return false;
            }

            var result = _scanner.Result! with { Vin = vin, Voltage = service._session.Snapshot.Voltage };
            Module = result.Modules.FirstOrDefault(m => m.Address == address);
            try
            {
                ScanId = service._scans.Save(result)?.Id;
            }
            catch (SqliteException)
            {
                // Lo leído vale igual para decir en qué quedó; quien necesite la copia mira si se guardó.
            }

            return true;
        }
    }

    private abstract class OperationJob(OperationService service, string kind) : WorkerJob(kind, JobPriority.Write)
    {
        private IDisposable? _pause;

        protected OperationService Service => service;

        /// <summary>La conexión con la que empezó; si cambia, la operación no sigue.</summary>
        protected IDiagnosisSource? Source { get; private set; }

        protected bool SameConnection => Source is not null && service._session.Source == Source;

        protected bool Start(string activity)
        {
            Source = service._session.Source;
            _pause = service._telemetry.Pause();
            service._session.SetActivity(activity);
            return Source is not null;
        }

        protected void Progress(byte address, string step) =>
            service._hub.Publish("operation.progress", new OperationProgress(ClearFaults, address, step));

        protected void Release()
        {
            _pause?.Dispose();
            service._session.SetActivity(null);
            lock (service._gate)
            {
                if (service._job == this)
                {
                    service._job = null;
                }
            }

            service._hub.Publish("operation.done", new { });
        }
    }

    private sealed class PrepareJob(OperationService service, byte address)
        : OperationJob(service, "preparar borrado de averías")
    {
        private readonly TaskCompletionSource<PreparedOperation> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<CarState> _observed = [];
        private string? _vin;
        private ModuleReread? _copy;
        private ModuleScan? _module;
        private DateTimeOffset _windowStart;

        public Task<PreparedOperation> Completion => _completion.Task;

        public override bool Step()
        {
            if (Source is null && !Start("Preparando el borrado de averías"))
            {
                return Fail("No hay conexión con el cable.");
            }

            if (!SameConnection)
            {
                return Fail("Se cerró la conexión.");
            }

            return _vin is null ? Identify() : _module is null ? Copy() : Observe();
        }

        public override void Cancelled() => Fail("Se ha cancelado la preparación.");

        public override void Failed(Exception error) => Fail(
            error is PolicyViolationException ? error.Message : $"Error interno: {error.Message}");

        /// <summary>Que sea el coche que se cree: el bastidor se lee otra vez, ahora.</summary>
        private bool Identify()
        {
            Progress(address, "Comprobando qué coche es");
            var vin = Source!.ReadVin();
            if (!vin.IsOk)
            {
                return Fail($"No se ha podido leer el bastidor: sin saber qué coche es no se borra nada. {vin.Problem}");
            }

            if (vin.Value != Service._session.Vehicle?.Vin)
            {
                return Fail("El bastidor no es el del coche escaneado. Vuelve a escanear.");
            }

            _vin = vin.Value;
            _copy = new ModuleReread(Service, Source!, _vin!, address);
            return false;
        }

        /// <summary>La lectura previa que exige T-502, guardada como un reintento del módulo.</summary>
        private bool Copy()
        {
            Progress(address, "Guardando la copia de las averías");
            if (!_copy!.Step())
            {
                return false;
            }

            if (_copy.Module is not { Status: ResultStatus.Ok, Faults: { } faults, RawIdentification: not null } module)
            {
                return Fail("No se han podido leer las averías: sin copia previa no se borra nada.");
            }

            if (_copy.ScanId is null)
            {
                return Fail("No se ha podido guardar la copia de las averías: sin ella no se borra nada.");
            }

            if (faults.Count == 0)
            {
                return Fail("No hay averías que borrar.");
            }

            // Lo que se borra no se recupera: la copia tiene que llevar también el detalle de cada una.
            if (faults.Where(f => f.DetailStatus != ResultStatus.Ok).Select(f => f.Code.ToString("X4")).ToList()
                is { Count: > 0 } incomplete)
            {
                return Fail($"No se ha podido leer el detalle de {string.Join(", ", incomplete)}: la copia estaría incompleta " +
                    "y no se borra nada.");
            }

            var decision = Service._policy.Check(
                address, KwpRequests.ClearFaults, Addressing.Physical, Service._session.VariantAt(address));
            if (!decision.Allowed)
            {
                return Fail(decision.Reason);
            }

            _module = module;
            _windowStart = Service._time.GetUtcNow();
            return false;
        }

        /// <summary>Tensión estable, motor y coche parados durante toda la observación.</summary>
        private bool Observe()
        {
            var (state, problem) = Service.ReadState(Source!);
            if (state is null)
            {
                return Fail(problem!);
            }

            _observed.Add(state);
            var elapsed = Service._time.GetUtcNow() - _windowStart;
            if (elapsed < TimeSpan.Zero)
            {
                return Fail("Ha cambiado la hora del ordenador: vuelve a empezar.");
            }

            var window = Service._options.VoltageWindow;
            var done = elapsed >= window;
            var conditions = CarConditions.Evaluate(_observed, done ? window : null);
            var met = conditions.All(c => c.Met);
            if (met && !done)
            {
                Progress(address, $"Comprobando la tensión ({(int)elapsed.TotalSeconds} de {window.TotalSeconds:0} s)");
                NotBefore = Service._time.GetUtcNow() + Service._options.VoltageSampling;
                return false;
            }

            return Complete(conditions, met);
        }

        private bool Complete(IReadOnlyList<OperationCondition> car, bool ready)
        {
            if (CancelRequested)
            {
                return Fail("Se ha cancelado la preparación.");
            }

            var copyId = _copy!.ScanId!.Value;
            var faults = _module!.Faults!.Select(f =>
            {
                var (text, original) = Service._views.FaultName(_module, f);
                return new OperationFault(f.Code, f.Code.ToString("X4"), text, original, new FaultStatus(f.Status).IsPresent);
            }).ToList();
            IReadOnlyList<OperationCondition> conditions =
            [
                new("car", $"Es el coche escaneado (bastidor {Vin.Mask(_vin!)})", true),
                new("copy", $"Copia de las averías y de su detalle guardada (lectura n.º {copyId})", true),
                .. car,
            ];
            var confirmations = Service.FirstOnImportant(_vin!, address)
                ? [.. ClearConfirmations, FirstOnImportantModule]
                : ClearConfirmations;
            string? key = null;
            DateTimeOffset? expires = null;
            if (ready)
            {
                key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                expires = Service._time.GetUtcNow() + Service._options.OperationKeyLifetime;
                lock (Service._gate)
                {
                    // Cancel() marca el trabajo con este mismo cerrojo: una clave cancelada no llega a guardarse.
                    if (!CancelRequested)
                    {
                        Service._pending =
                            new Pending(key, expires.Value, Source!, _vin!, _module, copyId, faults, confirmations);
                    }
                }
            }

            Release();
            Service._log.Audit(ready ? "borrado de averías preparado" : "borrado de averías no preparado", new
            {
                modulo = address.ToString("X2"),
                copia = copyId,
                condiciones = conditions.Where(c => !c.Met).Select(c => c.Text).ToList(),
            });
            _completion.TrySetResult(new PreparedOperation(
                key, expires, ClearFaults, ClearFaultsTitle, address, E90Modules.Find(address).ShortName, ClearEffect,
                conditions, confirmations, faults, copyId));
            return true;
        }

        private bool Fail(string reason)
        {
            Release();
            Service._log.Audit("borrado de averías no preparado", new { modulo = address.ToString("X2"), motivo = reason });
            _completion.TrySetException(new OperationRefusedException(reason));
            return true;
        }
    }

    private sealed class ExecuteJob(OperationService service, Pending pending) : OperationJob(service, "borrar averías")
    {
        /// <summary>Cuánto puede tardar el envío desde la última comprobación del coche; después se repite.</summary>
        private static readonly TimeSpan CheckIsFresh = TimeSpan.FromSeconds(3);

        /// <summary>Cuántas veces se repite antes de renunciar: algo va demasiado lento para escribir.</summary>
        private const int MaximumChecks = 3;

        private readonly TaskCompletionSource<OperationResult> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Phase _phase;
        private DateTimeOffset _checkedAt;
        private int _checks;
        private bool _announced;
        private bool _sent;
        private bool _reported;
        private SourceResult<bool>? _write;
        private ModuleReread? _after;

        private enum Phase
        {
            CheckModule,
            CheckFaults,
            CheckConditions,
            Write,
            Reread,
        }

        public Task<OperationResult> Completion => _completion.Task;

        public override bool Step()
        {
            if (Source is null && (!Start("Borrando averías") || Source != pending.Source))
            {
                return Abort("La conexión ha cambiado desde la preparación: vuelve a empezar.");
            }

            if (!_sent && !SameConnection)
            {
                return Abort("Se cerró la conexión.");
            }

            return _phase switch
            {
                Phase.CheckModule => CheckModule(),
                Phase.CheckFaults => CheckFaults(),
                Phase.CheckConditions => CheckConditions(),
                Phase.Write => Write(),
                _ => Reread(),
            };
        }

        public override void Cancelled() => Interrupted("Se ha cancelado.");

        public override void Failed(Exception error) => Interrupted(
            error is PolicyViolationException ? error.Message : $"Error interno: {error.Message}");

        /// <summary>Que siga siendo la misma centralita: el cable podría estar ya en otro coche.</summary>
        private bool CheckModule()
        {
            var identification = Source!.Identify(pending.Address);
            if (identification.Raw?.AsSpan().SequenceEqual(pending.Copy.RawIdentification) != true)
            {
                return Abort("El módulo ya no se identifica como al preparar: vuelve a empezar.");
            }

            _phase = Phase.CheckFaults;
            return false;
        }

        /// <summary>
        /// Desde la copia ha podido aparecer otra avería: se borraría sin que nadie la hubiera visto ni quedara guardada.
        /// </summary>
        private bool CheckFaults()
        {
            var now = Source!.ReadFaults(pending.Address);
            if (!now.IsOk)
            {
                return Abort($"No se ha podido comprobar que las averías sean las de la copia: {now.Problem}");
            }

            var before = pending.Copy.Faults!.Select(f => (f.Code, f.Status)).Order();
            if (!now.Value!.Select(f => (f.Code, f.Status.Raw)).Order().SequenceEqual(before))
            {
                return Abort("Las averías han cambiado desde que se guardó la copia: vuelve a empezar.");
            }

            _phase = Phase.CheckConditions;
            return false;
        }

        /// <summary>Lo último antes de enviar: desde la preparación han podido pasar hasta 60 segundos.</summary>
        private bool CheckConditions()
        {
            _checkedAt = Service._time.GetUtcNow();
            _checks++;
            var (state, problem) = Service.ReadState(Source!);
            if (state is null)
            {
                return Abort(problem!);
            }

            if (CarConditions.Unmet(state) is { } reason)
            {
                return Abort(reason);
            }

            _phase = Phase.Write;
            return false;
        }

        private bool Write()
        {
            var variant = Service._session.VariantAt(pending.Address);
            if (variant?.Sgbd != pending.Copy.Sgbd)
            {
                return Abort("La variante identificada del módulo ha cambiado.");
            }

            var grant = Service._policy.TryGrant(
                pending.Address, KwpRequests.ClearFaults, variant, Service._time.GetUtcNow(), out var decision);
            if (grant is null)
            {
                return Abort(decision.Reason);
            }

            Progress(pending.Address, "Borrando");
            try
            {
                if (!_announced)
                {
                    Service._operations.WillSend(
                        Id, pending.Address, E90Modules.Find(pending.Address).ShortName, pending.CopyScanId);
                    _announced = true;
                }
            }
            catch (SqliteException e)
            {
                return Abort($"no se puede anotar la operación en el registro ({e.Message}).");
            }

            // Un disco ocupado o el portátil suspendido pueden separar la comprobación del envío: con lo de antes no se envía,
            // y se vuelve a mirar todo, también que sean el mismo módulo y las mismas averías.
            var sinceCheck = Service._time.GetUtcNow() - _checkedAt;
            if (sinceCheck > CheckIsFresh || sinceCheck < TimeSpan.Zero)
            {
                _phase = Phase.CheckModule;
                return _checks >= MaximumChecks
                    && Abort("no se ha podido comprobar el coche justo antes de enviar; todo va demasiado lento.");
            }

            // Antes de enviar: si algo falla a partir de aquí, no se sabe si la centralita lo hizo.
            _sent = true;
            _phase = Phase.Reread;
            try
            {
                _write = Source!.ClearFaults(grant);
            }
            catch (PolicyViolationException e)
            {
                _sent = false; // La política la ha parado antes de salir.
                return Abort(e.Message);
            }

            NotBefore = Service._time.GetUtcNow() + Service._options.SettleDelay;
            return false;
        }

        private bool Reread()
        {
            if (!SameConnection || _write is { CableFailure: true })
            {
                return Complete(null);
            }

            Progress(pending.Address, "Releyendo las averías");
            _after ??= new ModuleReread(Service, Source!, pending.Vin, pending.Address);
            return _after.Step() && Complete(_after);
        }

        private void Interrupted(string reason)
        {
            if (_reported)
            {
                return;
            }

            if (_sent)
            {
                Complete(_after?.Module is null ? null : _after);
            }
            else
            {
                Abort(reason);
            }
        }

        private bool Abort(string reason) => Report(OperationOutcome.Aborted, $"No se ha enviado nada: {reason}", [], null);

        private bool Complete(ModuleReread? after)
        {
            var read = after?.Module is { Status: ResultStatus.Ok, Faults: { } list } ? list : null;
            var faults = pending.Copy.Faults!
                .Zip(pending.Faults, (before, shown) => new OperationFaultResult(shown.Code, shown.CodeHex, shown.Text,
                    shown.Original, Compare(before, read)))
                .ToList();
            foreach (var added in read?.Where(r => pending.Faults.All(f => f.Code != r.Code)) ?? [])
            {
                var (text, original) = Service._views.FaultName(after!.Module!, added);
                faults.Add(new OperationFaultResult(
                    added.Code, added.Code.ToString("X4"), text, original, FaultOutcome.New));
            }

            var (outcome, message) = ClearOutcome.Describe(_write, read is not null, faults);
            return Report(outcome, message, faults, after?.ScanId);
        }

        private static FaultOutcome Compare(ScannedFault before, IReadOnlyList<ScannedFault>? read) =>
            read is null ? FaultOutcome.Unread : ClearOutcome.Compare(before, read.FirstOrDefault(r => r.Code == before.Code));

        /// <summary>
        /// Da el resultado pase lo que pase: si no se puede anotar, queda sin terminar en el registro y el próximo arranque lo
        /// dirá.
        /// </summary>
        private bool Report(
            OperationOutcome outcome, string message, IReadOnlyList<OperationFaultResult> faults, long? afterScanId)
        {
            _reported = true;
            var result = new OperationResult(outcome, message, faults, pending.CopyScanId, afterScanId);
            try
            {
                Service._operations.Finish(Id, pending.Address, result);
                if (outcome == OperationOutcome.Verified && !Service._options.Simulate)
                {
                    Service._milestones.FirstClear(new Milestone3(Service._time.GetUtcNow(), pending.Vin, pending.Address));
                }
            }
            catch (SqliteException e)
            {
                result = result with { Message = $"{message} El resultado no se ha podido guardar: {e.Message}" };
            }

            Service._log.Audit("borrado de averías", new
            {
                modulo = pending.Address.ToString("X2"),
                resultado = outcome.ToString(),
                detalle = message,
                copia = pending.CopyScanId,
                relectura = afterScanId,
                averias = faults.Select(f => $"{f.CodeHex} {f.Result}").ToList(),
            });
            Release();
            _completion.TrySetResult(result);
            return true;
        }
    }
}
