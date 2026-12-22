using System.Net;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>De qué coche es cada lectura: por el bastidor o por sus piezas, nunca por ser el último visto.</summary>
public sealed class VehicleIdentityTests : IDisposable
{
    private const string MyVin = "VINDEPRUEBA00000A";
    private const string OtherVin = "VINDEPRUEBA00000B";

    private readonly string _directory = Directory.CreateTempSubdirectory("obd-carscan-coches-").FullName;
    private readonly Database _database;
    private readonly ScanStore _store;

    public VehicleIdentityTests()
    {
        _database = new Database(Path.Combine(_directory, "datos.sqlite"), DataOrigin.Real, pooled: false);
        _database.Initialize();
        _store = new ScanStore(_database, TimeProvider.System);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static int _minute;

    /// <summary>Un escaneo de un coche; sus centralitas se distinguen por la pieza y el día de fabricación.</summary>
    private static ScanResult Scan(string? vin, int car, params byte[] addresses) => new()
    {
        StartedAt = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero).AddMinutes(_minute++),
        Complete = true,
        Vin = vin,
        Modules = [.. addresses.Select(a => new ModuleScan(a)
        {
            Identification = Identification.Decode(SimulatedCar.Identification(
                a, 0x0040, "WB", new DateOnly(2009, 1 + (car % 12), 1 + (a % 28)), 1)),
        })],
    };

    private static readonly byte[] Modules = [0x00, 0x12, 0x29, 0x40, 0x60];

    [Fact]
    public void Sin_bastidor_se_reconoce_por_sus_piezas()
    {
        var mine = _store.Save(Scan(MyVin, 1, Modules)).VehicleId;
        var other = _store.Save(Scan(OtherVin, 2, Modules)).VehicleId;
        Assert.NotEqual(mine, other);

        // El último visto es el otro, pero las piezas dicen que es el mío.
        Assert.Equal(mine, _store.Save(Scan(null, 1, Modules)).VehicleId);
    }

    /// <summary>Regresión: un escaneo sin bastidor se guardaba en el historial del último coche visto.</summary>
    [Fact]
    public void Un_coche_que_no_se_reconoce_no_se_apunta_al_ultimo_visto()
    {
        var mine = _store.Save(Scan(MyVin, 1, Modules)).VehicleId;

        Assert.NotEqual(mine, _store.Save(Scan(null, 2, Modules)).VehicleId);
        // Con tan pocas centralitas no se puede saber.
        Assert.NotEqual(mine, _store.Save(Scan(null, 1, 0x12, 0x29)).VehicleId);
    }

    [Fact]
    public void Una_centralita_cambiada_no_lo_convierte_en_otro_coche()
    {
        var mine = _store.Save(Scan(MyVin, 1, Modules)).VehicleId;
        var scan = Scan(null, 1, Modules);
        var changed = scan with { Modules = [Scan(null, 5, 0x12).Modules[0], .. scan.Modules.Where(m => m.Address != 0x12)] };

        Assert.Equal(mine, _store.Save(changed).VehicleId);
    }

    [Fact]
    public void Un_coche_sin_bastidor_lo_recibe_solo_si_es_el()
    {
        var unknown = _store.Save(Scan(null, 1, Modules)).VehicleId;

        var other = _store.Save(Scan(OtherVin, 2, Modules)).VehicleId;
        Assert.NotEqual(unknown, other);
        Assert.Null(_store.Vehicle(unknown)!.Vin);

        Assert.Equal(unknown, _store.Save(Scan(MyVin, 1, Modules)).VehicleId);
        Assert.Equal(MyVin, _store.Vehicle(unknown)!.Vin);
    }

    [Fact]
    public void En_la_misma_conexion_es_el_mismo_coche_salvo_que_el_bastidor_diga_otra_cosa()
    {
        var mine = _store.Save(Scan(MyVin, 1, Modules)).VehicleId;
        var other = _store.Save(Scan(OtherVin, 2, Modules)).VehicleId;

        Assert.Equal(mine, _store.Save(Scan(null, 1, 0x72), sameVehicle: mine).VehicleId);
        Assert.Equal(other, _store.Save(Scan(OtherVin, 2, 0x72), sameVehicle: mine).VehicleId);
    }

    [Fact]
    public void El_libro_empezado_antes_de_conectar_es_del_primer_coche()
    {
        var book = _store.CurrentOrNew().Id;

        Assert.Equal(book, _store.Save(Scan(MyVin, 1, Modules)).VehicleId);
        Assert.Equal(MyVin, _store.Vehicle(book)!.Vin);
        Assert.NotEqual(book, _store.Save(Scan(OtherVin, 2, Modules)).VehicleId);
    }

    [Fact]
    public void Una_grabacion_sin_escanear_es_del_coche_con_esa_DDE()
    {
        var mine = _store.Save(Scan(MyVin, 1, Modules)).VehicleId;
        _store.Save(Scan(OtherVin, 2, Modules));

        Assert.Equal(mine, _store.WithEngine(Scan(null, 1, 0x12).Modules[0].Identification!, null).Id);
        var unknown = _store.WithEngine(Scan(null, 3, 0x12).Modules[0].Identification!, null);
        Assert.Null(unknown.Vin);
        Assert.Equal(unknown.Id, _store.WithEngine(Scan(null, 3, 0x12).Modules[0].Identification!, null).Id);
    }

    /// <summary>
    /// Regresión: el informe de un escaneo llevaba el bastidor del último coche, y dos coches se comparaban como si fueran
    /// uno.
    /// </summary>
    [Fact]
    public async Task Cada_informe_lleva_el_bastidor_de_su_coche_y_dos_coches_no_se_comparan()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var first = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        service.Cable.Car.Ecu(0x40).Vin = OtherVin;
        (await service.Send(HttpMethod.Post, "/api/session/disconnect", window)).EnsureSuccessStatusCode();
        await service.Connect(window);
        window.Forget();
        var second = (await service.Scan(window)).GetProperty("scanId").GetInt64();

        var mine = await service.Http.GetStringAsync($"/api/scans/{first}/report?vin=true");
        Assert.Contains(SimulatedCar.DemoVin, mine, StringComparison.Ordinal);
        Assert.DoesNotContain(OtherVin, mine, StringComparison.Ordinal);
        Assert.Contains(OtherVin, await service.Http.GetStringAsync($"/api/scans/{second}/report?vin=true"), StringComparison.Ordinal);

        var diff = await service.Get($"/api/scans/{first}/diff/{second}");
        Assert.Contains("dos coches", diff.GetProperty("problem").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, diff.GetProperty("modules").GetArrayLength());

        // Y ninguno de los dos bastidores sale en el registro exportado.
        var export = (await service.Get("/api/audit/export")).GetRawText();
        foreach (var vin in new[] { SimulatedCar.DemoVin, OtherVin })
        {
            Assert.DoesNotContain(Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(vin)), export, StringComparison.Ordinal);
        }
    }

    /// <summary>Regresión: a un coche se le echaban en falta los módulos opcionales que llevaba el anterior.</summary>
    [Fact]
    public async Task A_otro_coche_no_se_le_echa_en_falta_lo_que_llevaba_el_anterior()
    {
        const byte phone = 0x55;
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        await using var service = await RunningService.Start(cable);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        async Task<string?> PhoneAfterScan()
        {
            window.Forget();
            await service.Scan(window);
            return (await service.Get("/api/modules")).GetProperty("modules").EnumerateArray()
                .Where(m => m.GetProperty("address").GetInt32() == phone)
                .Select(m => m.GetProperty("state").GetString()).SingleOrDefault();
        }

        // Deja de contestar en el mismo coche: se dice, porque se sabe que lo lleva.
        cable.Behaviour = (target, _) => target == phone ? Misbehaviour.Silent : Misbehaviour.None;
        Assert.Equal("no_response", await PhoneAfterScan());

        // En otro coche no se sabe si lo lleva: no se inventa que falle.
        cable.Car.Ecu(0x40).Vin = OtherVin;
        Assert.Null(await PhoneAfterScan());
    }

    /// <summary>Regresión: el último borrado se enseñaba aunque fuera de otro coche.</summary>
    [Fact]
    public async Task El_ultimo_borrado_de_otro_coche_no_se_ensena()
    {
        await using var setup = await ClearSetup.Start();
        await setup.Executed((await setup.Prepare()).GetProperty("key").GetString()!);
        Assert.Equal(0x12, (await setup.Service.Get("/api/operations/12/last")).GetProperty("address").GetInt32());

        setup.Cable.Car.Ecu(0x40).Vin = OtherVin;
        setup.Window.Forget();
        await setup.Service.Scan(setup.Window);

        Assert.Equal(HttpStatusCode.NoContent, (await setup.Service.Http.GetAsync("/api/operations/12/last")).StatusCode);
    }

    [Fact]
    public async Task El_bastidor_se_lee_primero_y_consta_aunque_el_escaneo_se_corte()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        service.Cable.ResponseDelay = TimeSpan.FromMilliseconds(60);
        (await service.Send(HttpMethod.Post, "/api/scans", window)).EnsureSuccessStatusCode();
        await window.WaitFor("scan.progress", p => p.GetProperty("module").GetInt32() == 2, TimeSpan.FromSeconds(10));
        service.Cable.Unplugged = true;

        var done = await window.WaitFor("scan.done", _ => true, TimeSpan.FromSeconds(10));

        Assert.False(done.GetProperty("complete").GetBoolean());
        var vin = await service.Get("/api/vehicle/vin");
        Assert.Equal(SimulatedCar.DemoVin, vin.GetProperty("vin").GetString());
        var requests = service.Cable.Requests.ToList();
        Assert.True(requests.FindIndex(r => r.Data is [0x22, 0x10, 0x10]) < requests.FindIndex(r => r.Data is [0x18, ..]));
    }

    [Fact]
    public async Task Una_centralita_que_repite_un_codigo_no_rompe_la_comparacion()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        cable.Script = (target, data) => target == 0x72 && data is [0x18, ..]
            ? [SimulatedFrame.From(0x72, 2, 0x58, 0x02, 0x9C, 0xB2, 0x24, 0x9C, 0xB2, 0x61)]
            : null;
        await using var service = await RunningService.Start(cable);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var first = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        window.Forget();
        var second = (await service.Scan(window)).GetProperty("scanId").GetInt64();

        var diff = await service.Get($"/api/scans/{first}/diff/{second}");

        var lights = diff.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("address").GetInt32() == 0x72);
        Assert.Single(lights.GetProperty("persistent").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, diff.GetProperty("problem").ValueKind);
    }

    [Fact]
    public async Task El_informe_dice_si_la_bateria_estaba_baja_y_no_cuenta_como_sin_leer_lo_que_no_lleva()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x12).LiveRaw[0x012C] = [0x71, 0x5F]; // 11,29 V
        await using var service = await RunningService.Start(new SimulatedCable(car));
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var scan = (await service.Scan(window)).GetProperty("scanId").GetInt64();

        var html = await service.Http.GetStringAsync($"/api/scans/{scan}/report");

        Assert.Contains("11,3 V · <b>baja</b>", html, StringComparison.Ordinal);
        Assert.Contains("puede que este coche no los lleve: EGS", html, StringComparison.Ordinal);
        Assert.Contains("16 módulos leídos, 0 sin leer", html, StringComparison.Ordinal);
        Assert.Equal(11.29, (await service.Get("/api/scans"))[0].GetProperty("voltage").GetDouble(), 2);
    }
}
