using System.Security.Cryptography;
using System.Text;
using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Faults;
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
public sealed class OperationService
{
    public const string ClearFaults = "clear-faults";

    private const string ClearFaultsTitle = "Borrar averías";

    /// <summary>Tensión mínima de una escritura de servicio (criterio propio y conservador, sección 7.2).</summary>
    private const double MinimumVoltage = 12.4;

    /// <summary>Variación máxima durante la observación para considerarla estable (criterio propio).</summary>
    private const double VoltageTolerance = 0.3;

    private const string ClearEffect =
        "Borra la memoria de averías de esta centralita, con los datos que guardó al aparecer cada una, y reinicia " +
        "los monitores de emisiones. No se puede deshacer: solo queda la copia que se guarda antes. Las averías cuya " +
        "causa siga presente volverán a aparecer.";

    private static readonly IReadOnlyList<OperationConfirmation> ClearConfirmations =
    [
        new("ignition", "El contacto está puesto y el motor parado."),
        new("parked", "El coche está detenido, con el freno de mano puesto."),
    ];

    private readonly DiagnosisWorker _worker;
    private readonly DiagnosisSession _session;
    private readonly ScanService _scans;
    private readonly ScanStore _store;
    private readonly ProfileManager _profile;
    private readonly TelemetryService _telemetry;
    private readonly DiagnosisViews _views;
    private readonly OperationPolicy _policy;
    private readonly Milestones _milestones;
    private readonly ClientHub _hub;
    private readonly LogStore _log;
    private readonly ServiceOptions _options;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private OperationJob? _job;
    private Pending? _pending;

    public OperationService(
        DiagnosisWorker worker, DiagnosisSession session, ScanService scans, ScanStore store, ProfileManager profile,
        TelemetryService telemetry, DiagnosisViews views, OperationPolicy policy, Milestones milestones, ClientHub hub,
        LogStore log, ServiceOptions options, TimeProvider time)
    {
        _worker = worker;
        _session = session;
        _scans = scans;
        _store = store;
        _profile = profile;
        _telemetry = telemetry;
        _views = views;
        _policy = policy;
        _milestones = milestones;
        _hub = hub;
        _log = log;
        _options = options;
        _time = time;
    }

    /// <summary>Lo preparado, a la espera de la confirmación.</summary>
    /// <param name="Source">La conexión con la que se preparó: si se vuelve a conectar, no vale.</param>
    /// <param name="Identification">Cómo se identificó el módulo, para comprobar que sigue siendo el mismo.</param>
    private sealed record Pending(
        string Key, DateTimeOffset ExpiresAt, IDiagnosisSource Source, byte Address, string Sgbd, byte[] Identification,
        long CopyScanId, IReadOnlyList<OperationFault> Faults);

    private sealed record CarState(double Voltage, double Speed, double Rpm);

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
            if (ClearConfirmations.Any(c => request.Confirmations?.Contains(c.Id) != true))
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
        (_options.Simulate || _milestones.Hito2Passed)
        && !HardLimits.NeverWritten.Contains(address)
        && _policy.Document.Rules.Any(r => r.Class == OperationClass.ServiceWrite
            && r.Matches(KwpRequests.ClearFaults) && r.Addresses?.Contains(address) == true);

    private string? Unavailable(byte address)
    {
        if (!_options.Simulate && !_milestones.ChargerAvailable)
        {
            return "Antes confirma en Ajustes que tienes un cargador o fuente para el coche.";
        }

        var snapshot = _session.Snapshot;
        if (snapshot.State != ConnectionState.Connected)
        {
            return "El coche no está conectado.";
        }

        if (snapshot.Moving)
        {
            return "El coche se está moviendo.";
        }

        var decision = _policy.Check(address, KwpRequests.ClearFaults, Addressing.Physical, _session.VariantAt(address));
        if (!decision.Allowed)
        {
            return decision.Reason;
        }

        var faults = _store.CurrentVehicle() is { } vehicle
            ? _store.LatestReads(vehicle.Id).FirstOrDefault(r => r.Module.Address == address)?.Module.Faults
            : null;
        return faults switch
        {
            null => "Primero lee las averías de este módulo.",
            { Count: 0 } => "No hay averías que borrar.",
            _ => null,
        };
    }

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

    /// <summary>Tensión, velocidad y régimen tal como los da la DDE ahora.</summary>
    private (CarState? State, string? Problem) ReadState(IDiagnosisSource source)
    {
        var engine = _session.VariantAt(KwpRequests.EngineAddress);
        var parameters = engine is null or { IsImmature: true }
            ? []
            : new[]
                {
                    DiagnosisSession.VoltageParameter, DiagnosisSession.SpeedParameter,
                    DiagnosisSession.EngineSpeedParameter,
                }
                .Select(engine.Parameter)
                .OfType<ParameterDefinition>()
                .Where(p => p.Size > 0)
                .ToList();
        if (parameters.Count != 3)
        {
            return (null, "La DDE no está identificada: no se pueden comprobar la tensión, la velocidad ni el motor.");
        }

        var values = source.ReadEngineValues(parameters, define: false);
        if (!values.IsOk)
        {
            return (null, $"No se han podido leer la tensión y el motor: {values.Problem}");
        }

        _session.Apply(values.Value!);
        var read = values.Value!.ToDictionary(v => v.Parameter.Name);
        return (new CarState(
            DiagnosisSession.Volts(read[DiagnosisSession.VoltageParameter]),
            read[DiagnosisSession.SpeedParameter].Value,
            read[DiagnosisSession.EngineSpeedParameter].Value), null);
    }

    private static string? Unmet(CarState state) =>
        state.Speed > 0 ? "El coche se está moviendo."
        : state.Rpm >= 1 ? "El motor está en marcha: páralo y deja el contacto puesto."
        : state.Voltage < MinimumVoltage ? $"La batería está a {Volts(state.Voltage)} V y hacen falta " +
            $"{Volts(MinimumVoltage)} V o más."
        : null;

    /// <param name="observed">Si la tensión se ha observado durante todo el tiempo previsto.</param>
    private List<OperationCondition> Conditions(CarState state, double spread, bool observed, long copyScanId) =>
    [
        new("copy", $"Copia de las averías guardada (lectura n.º {copyScanId})", true),
        new("speed", state.Speed > 0 ? "El coche se está moviendo" : "Coche detenido (0 km/h)", state.Speed <= 0),
        new("engine", state.Rpm >= 1
            ? $"Motor en marcha ({state.Rpm:0} rpm): páralo y deja el contacto puesto"
            : "Motor parado", state.Rpm < 1),
        state.Voltage < MinimumVoltage
            ? new("voltage", $"Batería a {Volts(state.Voltage)} V: hacen falta {Volts(MinimumVoltage)} V o más", false)
            : spread > VoltageTolerance
                ? new("voltage", $"Tensión inestable: ha variado {Volts(spread)} V", false)
                : new("voltage", observed
                    ? $"Batería a {Volts(state.Voltage)} V, estable {_options.VoltageWindow.TotalSeconds:0} s"
                    : $"Batería a {Volts(state.Voltage)} V", true),
    ];

    private static string Volts(double value) => value.ToString("0.0#", SpanishCulture.Value);

    /// <summary>Relee un módulo como un reintento de escaneo, petición a petición, y lo guarda.</summary>
    private sealed class ModuleReread(OperationService service, IDiagnosisSource source, byte address)
    {
        private readonly Scanner _scanner = new(source, service._profile.Store, service._time);
        private IEnumerator<ScanProgress>? _steps;

        public long? ScanId { get; private set; }

        public ModuleScan? Module { get; private set; }

        /// <returns>True cuando ha terminado.</returns>
        public bool Step()
        {
            _steps ??= _scanner.Run([], only: [address]).GetEnumerator();
            if (_steps.MoveNext())
            {
                return false;
            }

            var result = _scanner.Result!;
            ScanId = service._scans.Save(result)?.Id;
            Module = result.Modules.FirstOrDefault(m => m.Address == address);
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
        private readonly List<double> _voltages = [];
        private ModuleReread? _copy;
        private ModuleScan? _module;
        private DateTimeOffset _windowStart;

        public Task<PreparedOperation> Completion => _completion.Task;

        public override bool Step()
        {
            if (_copy is null)
            {
                if (!Start("Preparando el borrado de averías"))
                {
                    return Fail("No hay conexión con el cable.");
                }

                _copy = new ModuleReread(Service, Source!, address);
            }

            if (!SameConnection)
            {
                return Fail("Se cerró la conexión.");
            }

            return _module is null ? Copy() : Observe();
        }

        public override void Cancelled() => Fail("Se ha cancelado la preparación.");

        public override void Failed(Exception error) => Fail($"Error interno: {error.Message}");

        /// <summary>La lectura previa que exige T-502, guardada como un reintento del módulo.</summary>
        private bool Copy()
        {
            Progress(address, "Guardando la copia de las averías");
            if (!_copy!.Step())
            {
                return false;
            }

            if (_copy.Module is not { Status: ResultStatus.Ok, Faults: { } faults } || _copy.ScanId is null)
            {
                return Fail("No se han podido leer las averías: sin copia previa no se borra nada.");
            }

            if (faults.Count == 0)
            {
                return Fail("No hay averías que borrar.");
            }

            var decision = Service._policy.Check(
                address, KwpRequests.ClearFaults, Addressing.Physical, Service._session.VariantAt(address));
            if (!decision.Allowed)
            {
                return Fail(decision.Reason);
            }

            _module = _copy.Module;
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

            _voltages.Add(state.Voltage);
            var elapsed = Service._time.GetUtcNow() - _windowStart;
            var window = Service._options.VoltageWindow;
            var spread = _voltages.Max() - _voltages.Min();
            var ready = Unmet(state) is null && spread <= VoltageTolerance;
            if (ready && elapsed < window)
            {
                Progress(address, $"Comprobando la tensión ({(int)elapsed.TotalSeconds} de {window.TotalSeconds:0} s)");
                NotBefore = Service._time.GetUtcNow() + Service._options.VoltageSampling;
                return false;
            }

            return Complete(state, spread, ready, elapsed >= window);
        }

        private bool Complete(CarState state, double spread, bool ready, bool observed)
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
            var conditions = Service.Conditions(state, spread, observed, copyId);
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
                        Service._pending = new Pending(key, expires.Value, Source!, address, _module.Sgbd!,
                            _module.RawIdentification!, copyId, faults);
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
                conditions, ClearConfirmations, faults, copyId));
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
        private readonly TaskCompletionSource<OperationResult> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Phase _phase;
        private bool _sent;
        private SourceResult<bool>? _write;
        private ModuleReread? _after;

        private enum Phase
        {
            CheckConditions,
            CheckModule,
            Write,
            Reread,
        }

        public Task<OperationResult> Completion => _completion.Task;

        public override bool Step() => _phase switch
        {
            Phase.CheckConditions => CheckConditions(),
            Phase.CheckModule => CheckModule(),
            Phase.Write => Write(),
            _ => Reread(),
        };

        public override void Cancelled() => Interrupted("Se ha cancelado.");

        public override void Failed(Exception error) => Interrupted($"Error interno: {error.Message}");

        /// <summary>Se comprueban otra vez: desde la preparación han podido pasar hasta 60 segundos.</summary>
        private bool CheckConditions()
        {
            _phase = Phase.CheckModule;
            if (!Start("Borrando averías") || Source != pending.Source)
            {
                return Abort("La conexión ha cambiado desde la preparación: vuelve a empezar.");
            }

            var (state, problem) = Service.ReadState(Source!);
            if (state is null)
            {
                return Abort(problem!);
            }

            return Unmet(state) is { } reason ? Abort(reason) : false;
        }

        /// <summary>Que siga siendo la misma centralita: el cable podría estar ya en otro coche.</summary>
        private bool CheckModule()
        {
            if (!SameConnection)
            {
                return Abort("Se cerró la conexión.");
            }

            var identification = Source!.Identify(pending.Address);
            if (identification.Raw?.AsSpan().SequenceEqual(pending.Identification) != true)
            {
                return Abort("El módulo ya no se identifica como al preparar: vuelve a empezar.");
            }

            _phase = Phase.Write;
            return false;
        }

        private bool Write()
        {
            if (!SameConnection)
            {
                return Abort("Se cerró la conexión.");
            }

            var variant = Service._session.VariantAt(pending.Address);
            if (variant?.Sgbd != pending.Sgbd)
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
            _after ??= new ModuleReread(Service, Source!, pending.Address);
            return _after.Step() && Complete(_after);
        }

        private void Interrupted(string reason)
        {
            if (_sent)
            {
                Complete(null);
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
            var faults = pending.Faults
                .Select(f => new OperationFaultResult(f.Code, f.CodeHex, f.Text, f.Original,
                    read is null ? FaultOutcome.Unread
                    : read.Any(r => r.Code == f.Code) ? FaultOutcome.Present
                    : FaultOutcome.Cleared))
                .ToList();
            foreach (var added in read?.Where(r => pending.Faults.All(f => f.Code != r.Code)) ?? [])
            {
                var (text, original) = Service._views.FaultName(after!.Module!, added);
                faults.Add(new OperationFaultResult(
                    added.Code, added.Code.ToString("X4"), text, original, FaultOutcome.New));
            }

            var (outcome, message) = Describe(_write, read is not null, faults);
            return Report(outcome, message, faults, after?.ScanId);
        }

        private static (OperationOutcome, string) Describe(
            SourceResult<bool>? write, bool reread, IReadOnlyList<OperationFaultResult> faults)
        {
            var gone = faults.Count(f => f.Result == FaultOutcome.Cleared);
            var present = faults.Count(f => f.Result == FaultOutcome.Present);
            var found = faults.Count(f => f.Result == FaultOutcome.New);
            var after = reread
                ? $" Al releer, {Count(gone, "ya no está", "ya no están")} y {Count(present, "sigue", "siguen")}."
                : " No se han podido releer las averías: escanea el módulo para ver cómo quedó.";
            if (write is { IsOk: true })
            {
                if (!reread)
                {
                    return (OperationOutcome.Unknown, "La centralita aceptó el borrado, pero no se han podido releer las " +
                        "averías: escanea el módulo para ver cómo quedó.");
                }

                var message = present == 0
                    ? "Borrado y comprobado: al releer no queda ninguna de las anteriores. Si su causa sigue, pueden " +
                      "volver al arrancar o circular."
                    : $"Borrado y comprobado: {Count(gone, "borrada", "borradas")} y {Count(present, "ha vuelto", "han vuelto")}, " +
                      "señal de que su causa sigue presente.";
                return (OperationOutcome.Verified,
                    found > 0 ? $"{message} Además, {Count(found, "nueva", "nuevas")}." : message);
            }

            return write is { Status: ResultStatus.Rejected }
                ? (OperationOutcome.Rejected, $"La centralita ha rechazado el borrado ({write.Problem}).{after}")
                : (OperationOutcome.Unknown,
                    $"No se sabe si la centralita borró ({write?.Problem ?? "no hubo respuesta"}) y no se ha vuelto a enviar.{after}");
        }

        private static string Count(int number, string one, string many) => $"{number} {(number == 1 ? one : many)}";

        private bool Report(
            OperationOutcome outcome, string message, IReadOnlyList<OperationFaultResult> faults, long? afterScanId)
        {
            Release();
            Service._log.Audit("borrado de averías", new
            {
                modulo = pending.Address.ToString("X2"),
                resultado = outcome.ToString(),
                detalle = message,
                copia = pending.CopyScanId,
                relectura = afterScanId,
                borradas = faults.Where(f => f.Result == FaultOutcome.Cleared).Select(f => f.CodeHex).ToList(),
                presentes = faults.Where(f => f.Result == FaultOutcome.Present).Select(f => f.CodeHex).ToList(),
                nuevas = faults.Where(f => f.Result == FaultOutcome.New).Select(f => f.CodeHex).ToList(),
            });
            _completion.TrySetResult(new OperationResult(outcome, message, faults, pending.CopyScanId, afterScanId));
            return true;
        }
    }
}
