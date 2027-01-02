using Microsoft.Extensions.Logging.Abstractions;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Tests.Support;

/// <summary>
/// La sesión con un reloj manual y un cable que contesta al instante: permite comprobar qué se pregunta en una hora sin
/// esperar una hora.
/// </summary>
internal sealed class SessionHarness : ICableFactory, IEcuBus
{
    private readonly string _directory = Directory.CreateTempSubdirectory("obd-carscan-sesion-").FullName;
    private readonly List<(DateTimeOffset At, byte Address, byte[] Request)> _asked = [];

    public SessionHarness()
    {
        var options = new ServiceOptions { DataDirectory = _directory, ProfilePath = DemoProfile.Path };
        var database = new Database(options.Database, options.Origin);
        database.Initialize();
        Settings = new SettingsStore(database);
        Log = new LogStore(database, Time, NullLogger<LogStore>.Instance);
        var profile = new ProfileManager(options, Log, NullLogger<ProfileManager>.Instance);
        profile.Load();
        Worker = new DiagnosisWorker(NullLogger<DiagnosisWorker>.Instance, Time);
        Cars = new CarSelection(Settings, Log);
        Session = new DiagnosisSession(this, profile, OperationPolicy.Default(), WriteLock.Closed, Log, Worker, Cars, options, Time,
            NullLogger<DiagnosisSession>.Instance)
        {
            HasClients = () => Watching,
        };
    }

    public ManualTime Time { get; } = new();

    public LogStore Log { get; }

    public SettingsStore Settings { get; }

    public DiagnosisWorker Worker { get; }

    public CarSelection Cars { get; }

    public DiagnosisSession Session { get; }

    public bool Watching { get; set; } = true;

    /// <summary>El cable está en el USB.</summary>
    public bool Plugged { get; set; } = true;

    /// <summary>Qué pasa con cada petición; por defecto, contesta el coche de demostración.</summary>
    public Func<byte, byte[], ExchangeStatus> Outcome { get; set; } = (_, _) => ExchangeStatus.Ok;

    /// <summary>El que está enchufado, sea o no el elegido.</summary>
    public ObdCarScan.CableSimulator.SimulatedCar Car { get; set; } = DemoProfile.CreateCar();

    public IReadOnlyList<(DateTimeOffset At, byte Address, byte[] Request)> Asked => _asked;

    /// <summary>Deja pasar el tiempo como lo haría el hilo de diagnosis sin trabajos.</summary>
    public void Pass(TimeSpan duration)
    {
        var step = TimeSpan.FromMilliseconds(500);
        for (var passed = TimeSpan.Zero; passed < duration; passed += step)
        {
            Time.Advance(step);
            Session.Upkeep();
        }
    }

    public const string Port = "prueba";

    public string Choose(CarModel model, string? requested, string? current) => Port;

    public IEcuBus Open(CarModel model, string port) => this;

    public bool IsPresent(string port) => Plugged;

    public bool IsOpen => true;

    public Exchange Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        var copy = request.ToArray();
        _asked.Add((Time.GetUtcNow(), address, copy));
        var ecu = Car.Ecus.FirstOrDefault(e => e.Address == address);
        var status = ecu is null ? ExchangeStatus.NoResponse : Outcome(address, copy);
        var response = status == ExchangeStatus.Ok ? ecu!.Respond(copy) : null;
        return new Exchange
        {
            Address = address,
            Request = copy,
            Status = response is [0x7F, ..] ? ExchangeStatus.Rejected : status,
            Response = response,
            NegativeResponseCode = response is [0x7F, _, var code, ..] ? code : null,
            StartedAt = Time.GetUtcNow(),
            Duration = TimeSpan.Zero,
        };
    }

    public IReadOnlyList<Exchange> SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        _asked.Add((Time.GetUtcNow(), BmwFastFrame.FunctionalAddress, request.ToArray()));
        return [];
    }

    void IDisposable.Dispose()
    {
    }

    public void Clean()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, recursive: true);
    }
}
