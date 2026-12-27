using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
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
/// <para>
/// En el programa está cerrado: mientras el <see cref="WriteLock"/> no se abra en el código, no ofrece ni ejecuta nada y cada
/// intento queda anotado. Se conserva, con sus pruebas, para estudiarlo tras la validación física.
/// </para>
/// <para>
/// Ninguna condición se da por buena por falta de datos: lo que no se puede leer, contrastar o reconocer bloquea la
/// operación.
/// </para>
/// </remarks>
public sealed partial class OperationService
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
    private readonly WriteLock _writes;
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
        TelemetryService telemetry, DiagnosisViews views, CatalogService catalog, OperationPolicy policy, WriteLock writes,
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
        _writes = writes;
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
    /// <exception cref="WriteBlockedException">La aplicación es de solo lectura.</exception>
    public Task<PreparedOperation> Prepare(string operation, byte address)
    {
        CheckLock("preparar", address);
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
    /// <exception cref="WriteBlockedException">La aplicación es de solo lectura.</exception>
    public Task<OperationResult> Execute(ExecuteRequest request)
    {
        CheckLock("ejecutar", null);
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

            var name = _session.Model.Module(pending.Address).ShortName;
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
    /// Si la operación existe para este módulo: en un serie F, para ninguno. Antes del hito 2 las escrituras están ocultas; con el simulador
    /// no hay coche que comprobar.
    /// </summary>
    private bool Offered(byte address) => _writes.IsOpen && _session.Model.Protocol == DiagnosticProtocol.Kwp
        && (_options.Simulate || _milestones.Hito2((_session.Vehicle ?? _store.CurrentVehicle())?.Vin)?.Passed == true)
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
        .Select(r => _session.Model.Module(r.Module.Address).ShortName)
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

    /// <summary>Lo primero, antes de mirar ninguna otra condición: nada de lo declarado o guardado cambia la respuesta.</summary>
    private void CheckLock(string what, byte? address)
    {
        if (!_writes.IsOpen)
        {
            _log.Audit("escritura bloqueada: solo lectura",
                new { intento = what, direccion = address?.ToString("X2", CultureInfo.InvariantCulture) });
            throw new WriteBlockedException(WriteLock.Reason);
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
}
