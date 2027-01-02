using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>
/// La conexión con un cable de verdad: la misma fábrica que usa el programa, sin puerto por defecto. Las demás pruebas usan
/// el simulador, que sí lo tiene, y por eso no vieron que tres botones no funcionaban nunca con un cable.
/// </summary>
public sealed class PhysicalCableTests : IDisposable
{
    private readonly FakePorts _ports = new();
    private readonly SimulatedCable _cable = new(DemoProfile.CreateCar());
    private readonly List<string> _opened = [];
    private readonly string _data = Directory.CreateTempSubdirectory("obd-carscan-cable-").FullName;
    private Exception? _failure;

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private SerialCableFactory Factory(IServiceProvider services) => new(
        _ports, services.GetRequiredService<SettingsStore>(),
        (_, port) =>
        {
            _opened.Add(port);
            return _failure is null && !_cable.Unplugged
                ? EdiabasBus.OpenVirtual(_cable)
                : throw new BusOpenException("EDIABAS_IFH_0018", _failure);
        },
        port => !_cable.Unplugged && _ports.Plugged.Contains(port));

    private Task<RunningService> Start() => RunningService.Start(_cable, factory: Factory, data: _data);

    private static Task<HttpResponseMessage> Press(RunningService service, TestWindow window, string? port = null) =>
        service.Send(HttpMethod.Post, "/api/session/connect", window, new { port });

    private static async Task<string> Refusal(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
    }

    [Fact]
    public async Task Conectar_funciona_con_el_unico_cable_que_hay()
    {
        await using var service = await Start();
        await using var window = await service.OpenWindow();

        (await Press(service, window)).EnsureSuccessStatusCode();

        await service.WaitForState("connected", TimeSpan.FromSeconds(10));
        Assert.Equal(FakePorts.Kdcan, Assert.Single(_opened));
        Assert.Equal(FakePorts.Kdcan, (await service.Session()).GetProperty("port").GetString());
    }

    [Fact]
    public async Task Tras_desconectar_se_vuelve_a_conectar_con_el_mismo_boton()
    {
        await using var service = await Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        (await service.Send(HttpMethod.Post, "/api/session/disconnect", window)).EnsureSuccessStatusCode();
        Assert.False((await service.Session()).GetProperty("wantsConnection").GetBoolean());

        await service.Connect(window);

        Assert.Equal(2, _opened.Count);
    }

    [Fact]
    public async Task Reintentar_ahora_pregunta_en_el_acto()
    {
        _cable.IgnitionOn = false;
        await using var service = await Start();
        await using var window = await service.OpenWindow();
        (await Press(service, window)).EnsureSuccessStatusCode();
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));
        // Que la próxima pregunta automática quede lejos.
        await Task.Delay(3000);

        _cable.IgnitionOn = true;
        (await Press(service, window)).EnsureSuccessStatusCode();

        Assert.Equal("connected", (await service.Session()).GetProperty("state").GetString());
    }

    [Fact]
    public void Volver_a_buscar_el_coche_reanuda_la_busqueda_en_pausa()
    {
        var car = new SessionHarness { Outcome = (_, _) => ExchangeStatus.NoResponse };
        var cables = new SerialCableFactory(_ports, car.Settings);
        car.Session.Connect(FakePorts.Kdcan);
        car.Pass(TimeSpan.FromMinutes(6));
        Assert.True(car.Session.Snapshot.Paused);
        var asked = car.Asked.Count;

        // Lo que hace el servicio cuando el botón no dice ningún puerto.
        car.Outcome = (_, _) => ExchangeStatus.Ok;
        car.Session.Connect(cables.Choose(CarModel.E90, requested: null, car.Session.Snapshot.Port));

        Assert.Equal(asked + 1, car.Asked.Count);
        Assert.False(car.Session.Snapshot.Paused);
        Assert.Equal(ConnectionState.Connected, car.Session.Snapshot.State);
        Assert.Equal(FakePorts.Kdcan, car.Session.Snapshot.Port);
        car.Clean();
    }

    [Fact]
    public void Se_sigue_buscando_en_el_mismo_puerto_aunque_ahora_no_se_vea()
    {
        var car = new SessionHarness();
        _ports.Plugged.Clear();

        Assert.Equal(FakePorts.Kdcan, new SerialCableFactory(_ports, car.Settings).Choose(CarModel.E90, null, FakePorts.Kdcan));
        car.Clean();
    }

    /// <summary>El cable salió malo y se ha enchufado otro sin cerrar el programa.</summary>
    [Fact]
    public void Si_se_ha_cambiado_el_cable_por_otro_se_usa_el_nuevo()
    {
        var car = new SessionHarness();
        var cables = new SerialCableFactory(_ports, car.Settings);
        cables.Choose(CarModel.E90, FakePorts.Kdcan, null);
        _ports.Plugged[0] = FakePorts.Another;

        Assert.Equal(FakePorts.Another, cables.Choose(CarModel.E90, null, FakePorts.Kdcan));

        // Si no está claro cuál es el nuevo, se sigue con el de antes hasta que se elija.
        _ports.Plugged[0] = FakePorts.Arduino;
        Assert.Equal(FakePorts.Kdcan, cables.Choose(CarModel.E90, null, FakePorts.Kdcan));
        car.Clean();
    }

    [Fact]
    public async Task Sin_cable_se_dice_y_no_se_intenta_abrir_nada()
    {
        _ports.Plugged.Clear();
        await using var service = await Start();
        await using var window = await service.OpenWindow();

        Assert.Contains("No se ve ningún cable", await Refusal(await Press(service, window)), StringComparison.Ordinal);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task Con_varios_cables_hay_que_elegir_y_la_eleccion_se_recuerda_al_reabrir_el_programa()
    {
        _ports.Plugged.Insert(0, FakePorts.Another);
        await using (var service = await Start())
        {
            service.KeepData = true;
            await using var window = await service.OpenWindow();
            Assert.Contains("Hay varios cables", await Refusal(await Press(service, window)), StringComparison.Ordinal);
            // La interfaz manda el nombre estable; el corto también vale.
            (await Press(service, window, "/dev/ttyUSB1")).EnsureSuccessStatusCode();
            await service.WaitForState("connected", TimeSpan.FromSeconds(10));
            Assert.Equal(FakePorts.Kdcan, Assert.Single(_opened));
        }

        await using var again = await Start();
        await using var after = await again.OpenWindow();
        Assert.False((await again.Session()).GetProperty("wantsConnection").GetBoolean());
        (await Press(again, after)).EnsureSuccessStatusCode();
        await again.WaitForState("connected", TimeSpan.FromSeconds(10));
        Assert.Equal([FakePorts.Kdcan, FakePorts.Kdcan], _opened);
    }

    [Fact]
    public async Task Un_puerto_que_no_parece_un_cable_no_se_usa_sin_que_lo_digas()
    {
        _ports.Plugged.Clear();
        _ports.Plugged.Add(FakePorts.Arduino);
        await using var service = await Start();
        await using var window = await service.OpenWindow();

        Assert.Contains("Ninguno de los puertos USB parece un cable", await Refusal(await Press(service, window)),
            StringComparison.Ordinal);
        Assert.Empty(_opened);

        (await Press(service, window, FakePorts.Arduino)).EnsureSuccessStatusCode();
        Assert.Equal(FakePorts.Arduino, Assert.Single(_opened));
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("/dev/ttyS0")]
    [InlineData("../../dev/sda")]
    [InlineData("")]
    public async Task Solo_se_abren_los_puertos_que_se_ven(string port)
    {
        await using var service = await Start();
        await using var window = await service.OpenWindow();

        Assert.Contains("ya no está en el USB", await Refusal(await Press(service, window, port)), StringComparison.Ordinal);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task Un_puerto_ocupado_se_explica_no_se_abre_y_se_recupera_solo_al_quedar_libre()
    {
        const string busy = "El cable lo está usando otro programa: «python3» (proceso 824).";
        _ports.Blocked = busy;
        await using var service = await Start();
        await using var window = await service.OpenWindow();

        (await Press(service, window)).EnsureSuccessStatusCode();
        var session = await service.Session();
        Assert.Equal("cable_blocked", session.GetProperty("state").GetString());
        Assert.Equal(busy, session.GetProperty("problem").GetString());
        Assert.Empty(_opened);

        _ports.Blocked = null;
        await service.WaitForState("connected", TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task Si_falla_al_abrir_se_dice_por_que_y_no_un_codigo_del_motor()
    {
        _failure = new UnauthorizedAccessException();
        await using var service = await Start();
        await using var window = await service.OpenWindow();

        (await Press(service, window)).EnsureSuccessStatusCode();

        var session = await service.Session();
        Assert.Equal("cable_blocked", session.GetProperty("state").GetString());
        Assert.Equal("No se pudo abrir (prueba).", session.GetProperty("problem").GetString());
        Assert.DoesNotContain("IFH", session.GetProperty("problem").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Desenchufarlo_y_volver_a_enchufarlo_se_recupera_sin_tocar_nada()
    {
        await using var service = await Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);

        _cable.Unplugged = true;
        await service.WaitForState("no_cable", TimeSpan.FromSeconds(3));
        _cable.Unplugged = false;

        await service.WaitForState("connected", TimeSpan.FromSeconds(10));
        Assert.All(_opened, port => Assert.Equal(FakePorts.Kdcan, port));
    }
}
