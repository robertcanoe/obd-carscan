using System.Collections.Concurrent;
using System.Diagnostics;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Session;

/// <summary>
/// Estado del cable y del coche, reconexión y sondeo en reposo. Salvo <see cref="Snapshot"/>, todo se
/// llama desde el hilo de diagnosis.
/// </summary>
/// <remarks>
/// Por su cuenta, la aplicación solo habla con la electrónica del motor: para saber cuál es y para leer la tensión y la
/// velocidad. Buscar las demás centralitas lo pide siempre el usuario. Si el coche no contesta, cada vez se le pregunta
/// menos y a los cinco minutos se deja de hacerlo: un coche con el contacto quitado tiene que poder dormirse.
/// </remarks>
public sealed partial class DiagnosisSession : IExchangeLog, IMotionInterlock, IDisposable
{
    /// <summary>Por debajo se avisa aunque solo se lea (criterio propio, sección 7.2 del roadmap).</summary>
    public const double LowVoltage = 12.0;

    private const int UnansweredBeforeSilent = 3;

    private const string NotReachingCar =
        "El cable está en el USB, pero no llega nada del coche. Enchúfalo en la toma OBD.";

    private const string AdapterNotInCar =
        "El adaptador está en el USB, pero no le llega corriente del coche. Enchúfalo en la toma OBD.";

    private const string NobodyOnNetwork =
        "El adaptador tiene corriente del coche, pero en su red no le contesta nadie. Pon el contacto.";

    private const string StoppedAsking =
        "El coche lleva 5 minutos sin contestar y se ha dejado de preguntarle, para no mantenerlo despierto. " +
        "Pon el contacto y vuelve a buscarlo.";

    /// <summary>Cuánto vale «está parado» desde que lo dice el motor.</summary>
    private static readonly TimeSpan StationaryFor = TimeSpan.FromSeconds(15);

    /// <summary>Cuánto se recuerda que se movía, aunque el motor haya dejado de contestar.</summary>
    private static readonly TimeSpan MovingFor = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan PresenceInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(2);

    /// <summary>Tras este tiempo sin hablar con el coche podría ser otro: se vuelve a preguntar cuál es.</summary>
    private static readonly TimeSpan SameCarFor = TimeSpan.FromSeconds(30);

    /// <summary>Con un motor del que no se pueden leer valores, solo se comprueba que sigue ahí.</summary>
    private static readonly TimeSpan AliveInterval = TimeSpan.FromSeconds(10);

    /// <summary>Esperas entre preguntas a un coche que no contesta: suman cinco minutos, y después ninguna.</summary>
    private static readonly TimeSpan[] SilentWaits =
        [.. new[] { 2, 4, 8, 15, 30, 60, 60, 60, 60 }.Select(s => TimeSpan.FromSeconds(s))];

    private readonly ICableFactory _factory;
    private readonly ProfileManager _profile;
    private readonly OperationPolicy _policy;
    private readonly WriteLock _writes;
    private readonly LogStore _log;
    private readonly DiagnosisWorker _worker;
    private readonly CarSelection _cars;
    private readonly TimeProvider _time;
    private readonly ILogger<DiagnosisSession> _logger;
    // Los escribe el hilo de diagnosis y los leen las peticiones HTTP.
    private readonly ConcurrentDictionary<byte, string?> _inventory = [];
    private readonly ConcurrentDictionary<byte, Identification> _identified = [];
    private readonly ConcurrentDictionary<string, double> _highest = [];
    private readonly bool _simulated;

    private IEcuBus? _bus;
    private ConnectionState _state = ConnectionState.NoCable;
    private DateTimeOffset _since;
    private DateTimeOffset _lastExchange;
    private DateTimeOffset _lastPresenceCheck;
    private DateTimeOffset _lastUpkeep;
    private DateTimeOffset _retryAt;
    private bool _wasPresent = true;
    private bool _probing;
    private int _unanswered;
    private int _silentAsks;
    private bool _paused;
    private string? _port;
    private string? _problem;
    private string? _activity;
    private double? _voltage;
    private DateTimeOffset? _voltageAt;
    private double? _speed;
    private DateTimeOffset? _speedAt;
    private (double Speed, DateTimeOffset At)? _lastSpeed;
    private WorkerJob? _stoppedConfirmedFor;
    private bool _askAsTheOther;
    private bool _vinAsked;
    private volatile string? _vin;
    private AdapterView? _adapter;
    private volatile SessionSnapshot _snapshot;
    private volatile VehicleRecord? _vehicle;

    public DiagnosisSession(
        ICableFactory factory, ProfileManager profile, OperationPolicy policy, WriteLock writes, LogStore log,
        DiagnosisWorker worker, CarSelection cars, ServiceOptions options, TimeProvider time, ILogger<DiagnosisSession> logger)
    {
        _factory = factory;
        _profile = profile;
        _policy = policy;
        _writes = writes;
        _log = log;
        _worker = worker;
        _cars = cars;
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

    /// <summary>El coche con el que se habla: el elegido, o el que haya contestado.</summary>
    public CarModel Model => _cars.Current;

    /// <summary>La fuente de diagnosis mientras el puerto esté abierto.</summary>
    public IDiagnosisSource? Source { get; private set; }

    public GuardedBus? Bus { get; private set; }

    /// <summary>Lo que se sabe del movimiento, según la última velocidad que dio el motor.</summary>
    public Motion Motion
    {
        get
        {
            if (_lastSpeed is not { } last)
            {
                return Motion.Unknown;
            }

            // Una edad negativa es que el reloj se ha atrasado: no se sabe cuánto hace.
            var age = _time.GetUtcNow() - last.At;
            return last.Speed > 0
                ? age <= MovingFor ? Motion.Moving : Motion.Unknown
                : age >= TimeSpan.Zero && age <= StationaryFor ? Motion.Stationary : Motion.Unknown;
        }
    }

    string? IMotionInterlock.MotionProblem => Motion switch
    {
        Motion.Stationary => null,
        Motion.Moving => "El coche se está moviendo.",
        // El usuario ha confirmado que está parado, y solo para el trabajo que lo pidió.
        _ when _stoppedConfirmedFor is { } job && _worker.Current == job => null,
        _ => $"No consta que el coche esté parado: {Model.EngineName} no ha dado la velocidad.",
    };

    /// <summary>El coche guardado al que se está conectado, si ya se ha reconocido en esta conexión.</summary>
    public VehicleRecord? Vehicle => _vehicle;

    public void Recognize(VehicleRecord? vehicle) => _vehicle = vehicle;

    /// <summary>
    /// El bastidor que ha dado el coche al conectar. Solo se le pregunta entonces con un adaptador OBD; null si no, o si no lo ha dicho.
    /// </summary>
    public string? Vin => _vin;

    /// <summary>El valor más alto de un parámetro visto en esta conexión, o null si no se ha leído.</summary>
    public double? Highest(string parameter) => _highest.TryGetValue(parameter, out var value) ? value : null;

    public Identification? IdentificationAt(byte address) => _identified.GetValueOrDefault(address);

    public string? SgbdAt(byte address) => _inventory.GetValueOrDefault(address);

    public VariantData? VariantAt(byte address) =>
        SgbdAt(address) is { } sgbd ? _profile.For(Model)?.Variant(sgbd, IdentificationAt(address)) : null;

    /// <summary>La variante de la electrónica del motor; null si todavía no se ha identificado.</summary>
    public VariantData? Engine => VariantAt(Model.EngineAddress);

    public IReadOnlyCollection<byte> KnownModules => (IReadOnlyCollection<byte>)_inventory.Keys;

    /// <summary>Conecta a petición del usuario: también reanuda la búsqueda de un coche que no contestaba.</summary>
    public void Connect(string port)
    {
        _port = port;
        AskAgain();
        Close(ConnectionState.NoCable, null);
        TryOpen();
    }

    /// <summary>Vuelve a buscar las variantes (con un perfil recién generado) sin preguntar nada al coche.</summary>
    public void Reidentify()
    {
        foreach (var (address, identification) in _identified.ToList())
        {
            Remember(address, identification);
        }
    }

    public void Disconnect() => Disconnect("pedida por el usuario");

    private void Disconnect(string reason)
    {
        _port = null;
        AskAgain();
        Close(ConnectionState.NoCable, null);
        _log.Audit("desconexión", new { motivo = reason });
    }

    /// <summary>
    /// El usuario quiere ver el otro coche. Si estaba conectado, ese no es el que está enchufado: se suelta el cable. En el
    /// simulador, el cable se pasa al otro coche simulado.
    /// </summary>
    public void ChangeCar(CarModel model)
    {
        if (model == Model)
        {
            return;
        }

        var port = _port;
        if (port is not null)
        {
            Disconnect("cambio de coche");
        }

        Forget();
        _cars.Select(model);
        if (_simulated && port is not null)
        {
            Connect(_factory.Choose(model, null, null));
        }
        else
        {
            Publish();
        }
    }

    /// <summary>Lo que ocupa al trabajador, para mostrar «ocupado».</summary>
    public void SetActivity(string? activity)
    {
        _activity = activity;
        Publish();
    }

    /// <summary>
    /// El usuario dice que el coche está parado, porque el motor no da la velocidad. Vale solo para ese trabajo, y no
    /// vale nada si el motor dice que se mueve.
    /// </summary>
    public void ConfirmStopped(WorkerJob job) => _stoppedConfirmedFor = job;

    /// <summary>Recoge la tensión y la velocidad de una lectura: la velocidad decide el modo de conducción.</summary>
    public void Apply(IEnumerable<LiveValue> values)
    {
        var changed = false;
        foreach (var value in values)
        {
            _highest.AddOrUpdate(value.Parameter.Name, value.Value, (_, before) => Math.Max(before, value.Value));
            if (value.Parameter.Name == Model.VoltageParameter)
            {
                _voltage = Volts(value);
                _voltageAt = _time.GetUtcNow();
                changed = true;
            }
            else if (value.Parameter.Name == Model.SpeedParameter)
            {
                _speed = value.Value;
                _speedAt = _time.GetUtcNow();
                _lastSpeed = (value.Value, _speedAt.Value);
                changed = true;
            }
        }

        if (changed)
        {
            Publish();
        }
    }

    /// <summary>Lee ahora la tensión y la velocidad que da el motor, si su variante lo permite.</summary>
    /// <param name="once">Sin repetir la petición si no contesta.</param>
    /// <returns>La velocidad en km/h, o null si no se ha podido leer.</returns>
    public double? ReadEssentials(bool once = false)
    {
        var essentials = Essentials();
        if (Source is null || essentials.Count == 0)
        {
            return null;
        }

        var values = Source.ReadEngineValues(essentials, define: false, once);
        if (!values.IsOk)
        {
            return null;
        }

        Apply(values.Value!);
        return values.Value!.FirstOrDefault(v => v.Parameter.Name == Model.SpeedParameter)?.Value;
    }

    private List<ParameterDefinition> Essentials()
    {
        var engine = Engine;
        return engine is null or { IsImmature: true }
            ? []
            : new[] { engine.Parameter(Model.VoltageParameter), engine.Parameter(Model.SpeedParameter) }
                .OfType<ParameterDefinition>()
                .Where(p => p.Size > 0)
                .ToList();
    }

    /// <summary>Apunta la variante de un módulo identificado.</summary>
    public void Remember(byte address, Identification? identification, string? sgbd = null)
    {
        if (identification is not null)
        {
            _identified[address] = identification;
            sgbd ??= _profile.For(Model)?.Recognize(address, identification);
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
        if (now < _lastUpkeep)
        {
            // El reloj se ha atrasado: con las horas de antes no se volvería a preguntar hasta alcanzarlas.
            _lastPresenceCheck = DateTimeOffset.MinValue;
            _lastExchange = now - ProbeInterval;
            _retryAt = now;
        }

        _lastUpkeep = now;
        if (now - _lastPresenceCheck >= PresenceInterval)
        {
            _lastPresenceCheck = now;
            var present = _factory.IsPresent(_port);
            if (!present && _state != ConnectionState.NoCable)
            {
                Lose();
            }
            else if (present && !_wasPresent)
            {
                // Vuelve a estar enchufado: se reintenta ya.
                AskAgain();
                _retryAt = now;
            }

            _wasPresent = present;
        }

        if (_paused || !HasClients())
        {
            return;
        }

        if (_bus is null)
        {
            if (now >= _retryAt && _wasPresent)
            {
                TryOpen();
            }
        }
        // La telemetría no cuenta como ocupado: si el coche deja de contestar, ella tampoco pregunta.
        else if (!_worker.IsBusy && now - _lastExchange >= NextAsk())
        {
            Probe();
        }
    }

    /// <summary>Cuánto se espera para volver a preguntar si no hay nadie más usando el cable.</summary>
    private TimeSpan NextAsk() => _state == ConnectionState.Connected
        ? Essentials().Count > 0 ? ProbeInterval : AliveInterval
        : SilentWaits[Math.Min(_silentAsks, SilentWaits.Length - 1)];

    private void AskAgain()
    {
        _silentAsks = 0;
        _paused = false;
    }

    /// <summary>
    /// El coche no contesta: la próxima pregunta automática será más tarde, o ya no habrá más. Las que pide el usuario no
    /// cuentan.
    /// </summary>
    private void AskLater()
    {
        if (_worker.Current is null && ++_silentAsks >= SilentWaits.Length)
        {
            _paused = true;
            _problem = StoppedAsking;
            _log.Audit("se deja de preguntar al coche", new { puerto = _port });
        }

        ScheduleRetry();
    }

    private void ScheduleRetry() =>
        _retryAt = _time.GetUtcNow() + SilentWaits[Math.Min(_silentAsks, SilentWaits.Length - 1)];

    private void TryOpen()
    {
        var reopening = _state == ConnectionState.CableReady;
        Forget();
        try
        {
            _bus = _factory.Open(Model, _port!);
        }
        catch (BusOpenException e)
        {
            // Aquí no llega nada al coche: se puede seguir intentando, cada vez con más calma.
            _problem = e.Message;
            _silentAsks = Math.Min(_silentAsks + 1, SilentWaits.Length - 1);
            ScheduleRetry();
            SetState(_factory.IsPresent(_port!) ? ConnectionState.CableBlocked : ConnectionState.NoCable);
            return;
        }

        _adapter = _bus is AdapterBus adapter ? AdapterView.From(adapter.Identity) : null;
        Bus = new GuardedBus(_bus, PolicyFor(Model), VariantAt, this, this, _writes, _time);
        Source = SourceFor(Model, Bus);
        _askAsTheOther = false;
        _unanswered = 0;
        if (!reopening)
        {
            _problem = null;
            SetState(ConnectionState.CableReady);
            _log.Audit("conexión abierta", new { puerto = _port });
        }

        _probing = reopening;
        IdentifyEngine();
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

    /// <summary>Podría ser otro coche: lo que se sabía de este y de sus módulos ya no vale.</summary>
    private void Forget()
    {
        _inventory.Clear();
        _identified.Clear();
        _highest.Clear();
        _vehicle = null;
        _vin = null;
        _vinAsked = false;
    }

    private static IDiagnosisSource SourceFor(CarModel model, GuardedBus bus) => model.Protocol switch
    {
        DiagnosticProtocol.Uds => new UdsSource(bus),
        DiagnosticProtocol.Vag => new ObdSource(bus),
        _ => new KwpSource(bus),
    };

    private IRequestPolicy PolicyFor(CarModel model) => model.Cable == CableKind.Obd ? ObdPolicy.For(model) : _policy;

    /// <summary>
    /// Solo se pregunta al motor: hace falta para leer la velocidad, y hasta conocerla no se pregunta a nadie más.
    /// </summary>
    /// <remarks>
    /// Si es el de otro BMW rechaza la pregunta, y entonces se le hace la del otro: así se sabe cuál está enchufado aunque se haya
    /// elegido mal. A un coche callado se le pregunta una vez de cada manera, no dos veces cada vez.
    /// </remarks>
    private void IdentifyEngine()
    {
        try
        {
            var other = Other(Model);
            var asOther = _askAsTheOther && _state != ConnectionState.Connected && other is not null;
            var model = asOther ? other! : Model;
            var source = asOther ? SourceFor(model, Bus!) : Source!;
            var engine = source.Identify(model.EngineAddress, once: true);
            if (engine.Status == ResultStatus.Rejected && Other(model) is { } second)
            {
                model = second;
                source = model == Model ? Source! : SourceFor(model, Bus!);
                engine = source.Identify(model.EngineAddress, once: true);
            }

            _askAsTheOther = engine.Status == ResultStatus.NoResponse && !asOther;
            if (engine.IsOk && !IsAnotherCar(source, model))
            {
                if (model != Model)
                {
                    // Lo que se sabía era del otro.
                    Forget();
                    Source = source;
                    _cars.Select(model, recognized: true);
                }

                Remember(model.EngineAddress, engine.Value);
            }
        }
        finally
        {
            _probing = false;
        }
    }

    /// <summary>El otro coche que usa el mismo cable, si lo hay.</summary>
    private static CarModel? Other(CarModel model) => model.SameCable.FirstOrDefault(m => m != model);

    /// <summary>
    /// A la norma OBD-II contesta el motor de cualquier coche: antes de enseñar nada se mira el bastidor, una vez por conexión. Si es de
    /// otro coche se suelta el adaptador. Que no lo dé no dice que sea otro.
    /// </summary>
    private bool IsAnotherCar(IDiagnosisSource source, CarModel model)
    {
        if (model.VinPattern is null || _vinAsked)
        {
            return false;
        }

        _vinAsked = true;
        var vin = source.ReadVin();
        if (vin.Value is not { } number)
        {
            return vin.CableFailure;
        }

        if (model.Accepts(number))
        {
            _vin = number;
            return false;
        }

        _log.Audit("desconexión", new { motivo = "el bastidor es de otro coche" });
        _port = null;
        Close(ConnectionState.NoCable, model.NotThisCar);
        return true;
    }

    private void Probe()
    {
        _probing = true;
        if (_time.GetUtcNow() - _lastExchange >= SameCarFor)
        {
            Forget();
        }

        if (_state != ConnectionState.Connected || Essentials().Count == 0)
        {
            IdentifyEngine();
            return;
        }

        try
        {
            ReadEssentials(once: true);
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
        // Las lecturas automáticas no se anotan si salen bien: serían miles. Que haya que repetir una porque se perdió su eco,
        // sí: es lo que delata a un cable malo.
        var job = _worker.Current;
        var routine = _probing || job is { Priority: JobPriority.Telemetry } && exchange.IsOk;
        if (!routine || exchange is { Resent: true, Status: not ExchangeStatus.CableError })
        {
            _log.Telegram(exchange, addressing, Model, job?.Id, job?.Kind);
        }

        switch (exchange.Status)
        {
            case ExchangeStatus.CableError:
                Lose();
                break;
            case ExchangeStatus.Ok or ExchangeStatus.Rejected or ExchangeStatus.StillBusy:
                _unanswered = 0;
                AskAgain();
                _problem = null;
                SetState(ConnectionState.Connected);
                break;
            case ExchangeStatus.NoResponse when CountsAsSilence(exchange.Address):
                _unanswered++;
                if (_state != ConnectionState.Connected || _unanswered >= UnansweredBeforeSilent)
                {
                    _problem = exchange.Error != AdapterBus.NobodyThere ? null
                        : _adapter?.Warning is { } known ? $"{NobodyOnNetwork} {known}"
                        : NobodyOnNetwork;
                    Forget();
                    AskLater();
                    SetState(ConnectionState.CarSilent);
                }

                break;
        }
    }

    /// <summary>
    /// Que calle un módulo que quizá el coche no lleva no dice nada. El del motor lo llevan todos, y uno que ya había
    /// contestado debería seguir haciéndolo.
    /// </summary>
    private bool CountsAsSilence(byte address) =>
        address == Model.EngineAddress || BmwFastFrame.IsFunctional(address) || _inventory.ContainsKey(address);

    void IExchangeLog.Denied(byte address, ReadOnlyMemory<byte> request, string reason)
    {
        LogDenied(_logger, address, reason);
        _log.Audit("petición rechazada por la política",
            new { direccion = address.ToString("X2"), peticion = Convert.ToHexString(request.Span), motivo = reason });
    }

    /// <summary>
    /// El cable no responde. Si sigue en el USB, lo que falta es el coche: no es lo mismo que haberlo desenchufado.
    /// </summary>
    private void Lose()
    {
        var present = _port is not null && _factory.IsPresent(_port);
        // Sin cable no se intenta abrir nada hasta que vuelva a aparecer.
        _wasPresent = present;
        var state = present ? ConnectionState.CableReady : ConnectionState.NoCable;
        var problem = (present, Model.Cable) switch
        {
            (false, CableKind.Obd) => "Adaptador desconectado.",
            (false, _) => "Cable desconectado.",
            (true, CableKind.Obd) => AdapterNotInCar,
            (true, _) => NotReachingCar,
        };
        if (state != _state || problem != _problem)
        {
            _log.Audit("conexión perdida", new { puerto = _port, motivo = problem });
        }

        Close(state, problem);
        if (present)
        {
            AskLater();
            Publish();
        }
    }

    /// <summary>
    /// El puerto ha fallado y el cable parece seguir ahí. Al desenchufarlo, el sistema tarda un instante en quitarlo: se espera a saber
    /// cuál de las dos cosas ha pasado. Solo desde el hilo de diagnosis.
    /// </summary>
    public void WaitForUnplug(TimeSpan longest)
    {
        var watch = Stopwatch.StartNew();
        while (_state == ConnectionState.CableReady && _port is { } port)
        {
            if (!_factory.IsPresent(port))
            {
                Lose();
            }
            else if (watch.Elapsed >= longest)
            {
                return;
            }
            else
            {
                Thread.Sleep(50);
            }
        }
    }

    private void Close(ConnectionState state, string? problem)
    {
        _bus?.Dispose();
        _bus = null;
        Bus = null;
        Source = null;
        _adapter = null;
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
        _voltage < LowVoltage, _speed, _speedAt, _speed is > 0,
        _inventoryList = SameAs(_inventoryList, _inventory.Keys), _simulated,
        _port is not null && _bus is null && !_paused ? _retryAt : null, _paused, _adapter);

    private IReadOnlyList<int> _inventoryList = [];

    /// <summary>Conserva la lista anterior si no cambia, para que la igualdad del registro funcione.</summary>
    private static IReadOnlyList<int> SameAs(IReadOnlyList<int> previous, IEnumerable<byte> addresses)
    {
        var next = addresses.Select(a => (int)a).Order().ToList();
        return previous.SequenceEqual(next) ? previous : next;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Petición parada a {Address:X2}: {Reason}")]
    private static partial void LogDenied(ILogger logger, byte address, string reason);
}
