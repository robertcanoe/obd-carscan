using System.Collections.Concurrent;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Engine;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Session;

/// <summary>
/// Estado del cable y del coche, reconexión y sondeo en reposo. Salvo <see cref="Snapshot"/>, todo se
/// llama desde el hilo de diagnosis.
/// </summary>
public sealed partial class DiagnosisSession : IExchangeLog, IDisposable
{
    public const string VoltageParameter = "IUBAT2";
    public const string SpeedParameter = "OBD_PID0D_VehV_vSens";
    public const string EngineSpeedParameter = "INMOT";
    private const int UnansweredBeforeSilent = 3;
    private static readonly TimeSpan PresenceInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromSeconds(30);

    private readonly ICableFactory _factory;
    private readonly ProfileManager _profile;
    private readonly OperationPolicy _policy;
    private readonly LogStore _log;
    private readonly DiagnosisWorker _worker;
    private readonly TimeProvider _time;
    private readonly ILogger<DiagnosisSession> _logger;
    // Lo escribe el hilo de diagnosis y lo leen las peticiones HTTP.
    private readonly ConcurrentDictionary<byte, string?> _inventory = [];
    private readonly bool _simulated;

    private IEcuBus? _bus;
    private ConnectionState _state = ConnectionState.NoCable;
    private DateTimeOffset _since;
    private DateTimeOffset _lastExchange;
    private DateTimeOffset _lastPresenceCheck;
    private DateTimeOffset _retryAt;
    private TimeSpan _retryDelay = FirstRetry;
    private bool _wasPresent = true;
    private bool _probing;
    private int _unanswered;
    private string? _port;
    private string? _problem;
    private string? _activity;
    private double? _voltage;
    private DateTimeOffset? _voltageAt;
    private double? _speed;
    private DateTimeOffset? _speedAt;
    private volatile SessionSnapshot _snapshot;

    public DiagnosisSession(
        ICableFactory factory, ProfileManager profile, OperationPolicy policy, LogStore log, DiagnosisWorker worker,
        ServiceOptions options, TimeProvider time, ILogger<DiagnosisSession> logger)
    {
        _factory = factory;
        _profile = profile;
        _policy = policy;
        _log = log;
        _worker = worker;
        _time = time;
        _logger = logger;
        _simulated = options.Simulate;
        _since = time.GetUtcNow();
        _snapshot = Capture();
        worker.Upkeep = Upkeep;
        worker.Closing = CloseCable;
    }

    public event Action<SessionSnapshot>? Changed;

    /// <summary>Sin clientes no hay sondeo: el coche queda tranquilo.</summary>
    public Func<bool> HasClients { get; set; } = () => true;

    public SessionSnapshot Snapshot => _snapshot;

    /// <summary>La fuente de diagnosis mientras el puerto esté abierto.</summary>
    public IDiagnosisSource? Source { get; private set; }

    public GuardedBus? Bus { get; private set; }

    public string? SgbdAt(byte address) => _inventory.GetValueOrDefault(address);

    public VariantData? VariantAt(byte address) =>
        SgbdAt(address) is { } sgbd ? _profile.Store?.Variant(sgbd) : null;

    public IReadOnlyCollection<byte> KnownModules => (IReadOnlyCollection<byte>)_inventory.Keys;

    public void Connect(string? port)
    {
        _port = port ?? _factory.DefaultPort
            ?? throw new ArgumentException("Elige un puerto.");
        _retryDelay = FirstRetry;
        Close(ConnectionState.NoCable, null);
        TryOpen();
    }

    /// <summary>Vuelve a identificar los módulos (por ejemplo, con un perfil recién generado).</summary>
    public void Rediscover()
    {
        if (Source is not null)
        {
            Discover();
        }
    }

    public void Disconnect()
    {
        _port = null;
        Close(ConnectionState.NoCable, null);
        _log.Audit("desconexión", new { motivo = "pedida por el usuario" });
    }

    /// <summary>Lo que ocupa al trabajador, para mostrar «ocupado».</summary>
    public void SetActivity(string? activity)
    {
        _activity = activity;
        Publish();
    }

    /// <summary>Recoge la tensión y la velocidad de una lectura: la velocidad decide el modo de conducción.</summary>
    public void Apply(IEnumerable<LiveValue> values)
    {
        var changed = false;
        foreach (var value in values)
        {
            if (value.Parameter.Name == VoltageParameter)
            {
                _voltage = Volts(value);
                _voltageAt = _time.GetUtcNow();
                changed = true;
            }
            else if (value.Parameter.Name == SpeedParameter)
            {
                _speed = value.Value;
                _speedAt = _time.GetUtcNow();
                changed = true;
            }
        }

        if (changed)
        {
            Publish();
        }
    }

    /// <summary>Lee ahora la tensión y la velocidad de la DDE, si la variante lo permite.</summary>
    /// <returns>La velocidad en km/h, o null si no se ha podido leer.</returns>
    public double? ReadEssentials()
    {
        var essentials = Essentials();
        if (Source is null || essentials.Count == 0)
        {
            return null;
        }

        var values = Source.ReadEngineValues(essentials, define: false);
        if (!values.IsOk)
        {
            return null;
        }

        Apply(values.Value!);
        return values.Value!.Any(v => v.Parameter.Name == SpeedParameter) ? _speed : null;
    }

    private List<ParameterDefinition> Essentials()
    {
        var engine = VariantAt(KwpRequests.EngineAddress);
        return engine is null or { IsImmature: true }
            ? []
            : new[] { engine.Parameter(VoltageParameter), engine.Parameter(SpeedParameter) }
                .OfType<ParameterDefinition>()
                .Where(p => p.Size > 0)
                .ToList();
    }

    /// <summary>Apunta la variante de un módulo identificado.</summary>
    public void Remember(byte address, Identification? identification, string? sgbd = null)
    {
        if (sgbd is null && identification is not null && _profile.Store is { } store)
        {
            sgbd = VariantResolver.Resolve(store.Routing, address, identification.VariantIndex, identification.Family).Sgbd;
        }

        _inventory[address] = sgbd;
        Publish();
    }

    public void Upkeep()
    {
        if (_port is null)
        {
            return;
        }

        var now = _time.GetUtcNow();
        if (now - _lastPresenceCheck >= PresenceInterval)
        {
            _lastPresenceCheck = now;
            var present = _factory.IsPresent(_port);
            if (!present && _bus is not null)
            {
                Lose("Cable desconectado.");
            }
            else if (present && !_wasPresent && _bus is null)
            {
                // Vuelve a estar enchufado: se reintenta ya.
                _retryAt = now;
                _retryDelay = FirstRetry;
            }

            _wasPresent = present;
        }

        if (_bus is null)
        {
            if (now >= _retryAt && _wasPresent)
            {
                TryOpen();
            }
        }
        else if (!_worker.Any(_ => true) && HasClients() && now - _lastExchange >= ProbeInterval)
        {
            Probe();
        }
    }

    private void TryOpen()
    {
        try
        {
            _bus = _factory.Open(_port!);
        }
        catch (BusOpenException e)
        {
            _problem = e.Message;
            ScheduleRetry();
            SetState(ConnectionState.NoCable);
            return;
        }

        Bus = new GuardedBus(_bus, _policy, VariantAt, this, _time);
        Source = new DatabaseSource(Bus);
        _problem = null;
        _unanswered = 0;
        SetState(ConnectionState.CableReady);
        _log.Audit("conexión abierta", new { puerto = _port });
        Discover();
    }

    /// <summary>
    /// Cierra el puerto si el hilo de diagnosis ya ha terminado. Si sigue esperando al motor, lo cierra él
    /// al acabar: cerrarlo desde otro hilo a mitad de una petición puede dejar colgado el motor.
    /// </summary>
    public void Dispose()
    {
        if (!_worker.UsedElsewhere)
        {
            CloseCable();
        }
    }

    private void CloseCable()
    {
        _bus?.Dispose();
        _bus = null;
    }

    private void Discover()
    {
        var discovery = Source!.Discover();
        if (discovery.Value is { } modules)
        {
            foreach (var module in modules)
            {
                Remember(module.Address, module.Identification.Value);
            }
        }
    }

    private void Probe()
    {
        _probing = true;
        try
        {
            var essentials = Essentials();
            if (_state == ConnectionState.CarSilent || (essentials.Count == 0 && _inventory.Count == 0))
            {
                Discover();
            }
            else if (essentials.Count > 0)
            {
                ReadEssentials();
            }
            else
            {
                Source!.Identify(_inventory.Keys.Min());
            }
        }
        finally
        {
            _probing = false;
        }
    }

    public static double Volts(LiveValue value) =>
        string.Equals(value.Parameter.Unit, "mV", StringComparison.OrdinalIgnoreCase) ? value.Value / 1000 : value.Value;

    void IExchangeLog.Exchanged(Exchange exchange, Addressing addressing)
    {
        _lastExchange = _time.GetUtcNow();
        var job = _worker.Current;
        var routine = _probing || job is { Priority: JobPriority.Telemetry } && exchange.IsOk;
        if (!routine)
        {
            _log.Telegram(exchange, addressing, job?.Id, job?.Kind);
        }

        switch (exchange.Status)
        {
            case ExchangeStatus.CableError:
                Lose("Cable desconectado.");
                break;
            case ExchangeStatus.Ok or ExchangeStatus.Rejected:
                _unanswered = 0;
                _retryDelay = FirstRetry;
                _problem = null;
                SetState(ConnectionState.Connected);
                break;
            case ExchangeStatus.NoResponse:
                _unanswered++;
                if (_state == ConnectionState.CableReady || _unanswered >= UnansweredBeforeSilent)
                {
                    SetState(ConnectionState.CarSilent);
                }

                break;
        }
    }

    void IExchangeLog.Denied(byte address, ReadOnlyMemory<byte> request, string reason)
    {
        LogDenied(_logger, address, reason);
        _log.Audit("petición rechazada por la política",
            new { direccion = address.ToString("X2"), peticion = Convert.ToHexString(request.Span), motivo = reason });
    }

    private void Lose(string reason)
    {
        if (_bus is null)
        {
            return;
        }

        _log.Audit("conexión perdida", new { puerto = _port, motivo = reason });
        Close(ConnectionState.NoCable, reason);
        ScheduleRetry();
        Publish();
    }

    private void ScheduleRetry()
    {
        _retryAt = _time.GetUtcNow() + _retryDelay;
        _retryDelay = _retryDelay * 2 > LongestRetry ? LongestRetry : _retryDelay * 2;
    }

    private void Close(ConnectionState state, string? problem)
    {
        _bus?.Dispose();
        _bus = null;
        Bus = null;
        Source = null;
        _problem = problem;
        SetState(state);
    }

    private void SetState(ConnectionState state)
    {
        if (state != _state)
        {
            if (state is ConnectionState.Connected or ConnectionState.CarSilent)
            {
                _log.Audit(state == ConnectionState.Connected ? "el coche contesta" : "el coche no contesta",
                    new { puerto = _port });
            }

            _state = state;
            _since = _time.GetUtcNow();
        }

        // Sin respuesta del coche no se enseñan medidas antiguas.
        if (_state != ConnectionState.Connected)
        {
            _voltage = null;
            _voltageAt = null;
            _speed = null;
            _speedAt = null;
        }

        Publish();
    }

    private void Publish()
    {
        var next = Capture();
        if (next == _snapshot)
        {
            return;
        }

        _snapshot = next;
        Changed?.Invoke(next);
    }

    private SessionSnapshot Capture() => new(
        _state, _activity is not null, _activity, _port, _port is not null, _problem, _since, _voltage, _voltageAt,
        _speed, _speedAt, _speed is > 0, _inventoryList = SameAs(_inventoryList, _inventory.Keys), _simulated,
        _port is not null && _bus is null ? _retryAt : null);

    private IReadOnlyList<int> _inventoryList = [];

    /// <summary>Conserva la lista anterior si no cambia, para que la igualdad del registro funcione.</summary>
    private static IReadOnlyList<int> SameAs(IReadOnlyList<int> previous, IEnumerable<byte> addresses)
    {
        var next = addresses.Select(a => (int)a).Order().ToList();
        return previous.SequenceEqual(next) ? previous : next;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "La política ha rechazado una petición a {Address:X2}: {Reason}")]
    private static partial void LogDenied(ILogger logger, byte address, string reason);
}
