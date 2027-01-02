using System.Net;
using System.Text;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Cable;
using ObdCarScan.Service.Connection;
using ObdCarScan.Service.Reports;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Las pruebas de la primera conexión salen de lo medido: escaneos que se repiten, y qué se ha enviado y con qué resultado.</summary>
public sealed class ConnectionEvidenceTests : IDisposable
{
    private const string Vin = "VINDEPRUEBA00000A";
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Directory.CreateTempSubdirectory("obd-carscan-pruebas-").FullName;
    private readonly Database _database;
    private readonly ScanStore _store;

    public ConnectionEvidenceTests()
    {
        _database = new Database(Path.Combine(_directory, "datos.sqlite"), DataOrigin.Real, pooled: false);
        _database.Initialize();
        _store = Cars.Scans(_database);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static ModuleScan Module(byte address, params ushort[] faults) =>
        new(address) { Faults = [.. faults.Select(code => new ScannedFault(code, 0x20))] };

    private long Save(int minute, params ModuleScan[] modules) => Save(minute, complete: true, modules);

    private long Save(int minute, bool complete, params ModuleScan[] modules) => _store.Save(new ScanResult
    {
        StartedAt = Start.AddMinutes(minute),
        Complete = complete,
        Vin = Vin,
        Modules = modules,
    }).Id;

    private RepeatedReading Repeated() => RepeatedReading.Of(_store, _store.CurrentVehicle()?.Id);

    [Fact]
    public void Tres_escaneos_seguidos_iguales_son_tres_aunque_cambie_el_estado_de_una_averia()
    {
        Assert.Equal(0, Repeated().Equal);
        Save(0, Module(0x12, 0x4CE0), Module(0x29));
        Assert.Equal(1, Repeated().Equal);
        Save(3, new ModuleScan(0x12) { Faults = [new ScannedFault(0x4CE0, 0x64)] }, Module(0x29));
        var last = Save(6, Module(0x12, 0x4CE0), Module(0x29));

        var repeated = Repeated();

        Assert.Equal(RepeatedReading.Enough, repeated.Equal);
        Assert.Equal(last, repeated.Scans[0]);
        Assert.Empty(repeated.Differences);
        Assert.Null(repeated.Compared);
    }

    [Fact]
    public void Lo_que_sale_en_uno_y_no_en_el_otro_se_dice_y_corta_la_cuenta()
    {
        Save(0, Module(0x12, 0x4CE0), Module(0x29, 0x5DF0), Module(0x60));
        var before = Save(3, Module(0x12, 0x4CE0), Module(0x29, 0x5DF0), Module(0x60));
        Save(6, Module(0x12, 0x4CE0, 0x4D00),
            new ModuleScan(0x29) { Status = ResultStatus.NoResponse },
            new ModuleScan(0x60) { FaultsStatus = ResultStatus.CommError });

        var repeated = Repeated();

        Assert.Equal(1, repeated.Equal);
        Assert.Equal(before, repeated.Compared);
        Assert.Equal(
            ["DDE: la avería 4D00 solo salió la segunda vez.", "DSC solo contestó la primera vez.",
                "Las averías de KOMBI solo se pudieron leer la primera vez."],
            repeated.Differences);
    }

    [Fact]
    public void No_cuentan_los_incompletos_ni_los_de_otro_rato_ni_los_de_otro_coche()
    {
        Save(0, Module(0x12, 0x4CE0));
        Save(200, Module(0x12));
        Save(203, complete: false);
        Assert.Equal(1, Repeated().Equal);
        Assert.Empty(Repeated().Differences);
        Save(206, Module(0x12));
        Assert.Equal(2, Repeated().Equal);

        _store.Save(new ScanResult { StartedAt = Start.AddMinutes(207), Complete = true, Vin = "VINDEPRUEBA00000B", Modules = [Module(0x12)] });
        Assert.Equal(1, Repeated().Equal);
    }

    [Theory]
    [InlineData("1A80", "physical", true)]
    [InlineData("1A80", "functional", true)]
    [InlineData("174CE0", "physical", true)]
    [InlineData("2C10001A", "physical", true)]
    [InlineData("1802FFFF", "functional", false)]
    [InlineData("14FFFF", "physical", false)]
    [InlineData("2E1010", "physical", false)]
    [InlineData("30010700", "physical", false)]
    public void Se_distingue_una_lectura_conocida_de_todo_lo_demas(string request, string addressing, bool known) =>
        Assert.Equal(known, ConnectionReport.IsKnownRead(new RequestCount(request, addressing, 1, 1, 0, 0, 0, 0, 0, 10)));

    [Fact]
    public async Task El_informe_cuenta_como_ha_ido_sin_el_bastidor_ni_respuestas_del_coche()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var checks = service.Service<CableCheckService>();
        (checks.ShortRequests, checks.LongRequests) = (10, 5);
        (await service.Send(HttpMethod.Post, "/api/cable-checks", window)).EnsureSuccessStatusCode();
        await window.WaitFor("cable.done", _ => true, TimeSpan.FromSeconds(20));
        await service.Scan(window);
        service.Cable.Behaviour = (address, _) => address == 0x29 ? Misbehaviour.Silent : Misbehaviour.None;
        await service.Scan(window);
        service.Cable.Behaviour = null;

        var repeated = await service.Get("/api/connection/repeated");
        Assert.Equal(1, repeated.GetProperty("equal").GetInt32());
        Assert.Contains(repeated.GetProperty("differences").EnumerateArray(), d => d.GetString()!.StartsWith("DSC solo contestó", StringComparison.Ordinal));

        using var response = await service.Http.GetAsync("/api/connection/report");
        response.EnsureSuccessStatusCode();
        Assert.StartsWith("informe-conexion-", response.Content.Headers.ContentDisposition!.FileNameStar, StringComparison.Ordinal);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());

        Assert.Contains("y todas son lecturas conocidas.", html, StringComparison.Ordinal);
        Assert.Contains("El cable comunica bien: 15 de 15", html, StringComparison.Ordinal);
        Assert.Contains("18 02 FF FF", html, StringComparison.Ordinal);
        Assert.Contains("Solo lectura.", html, StringComparison.Ordinal);
        Assert.Contains("no leyeron lo mismo", html, StringComparison.Ordinal);
        Assert.Contains("fallos de comunicación", html, StringComparison.Ordinal);
        Assert.Contains("0x29", html, StringComparison.Ordinal);

        var vin = service.Service<ScanStore>().Vins().Single();
        Assert.DoesNotContain(vin, html, StringComparison.Ordinal);
        Assert.DoesNotContain(vin[^7..], html, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(Encoding.ASCII.GetBytes(vin)), html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Environment.UserName is "root" ? "/root" : Environment.UserName, html, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.MachineName, html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SIMULADO", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Las_veces_que_dice_que_ha_preguntado_son_las_que_ha_recibido_el_cable()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        await service.Scan(window);

        // De la DDE no se compara quién es ni sus valores: son las lecturas automáticas, y las que salen bien no se anotan.
        var received = service.Cable.Requests
            .Where(r => r.Data[0] is 0x17 or 0x18 or 0x22 || r.Target == 0xEF)
            .GroupBy(r => (Convert.ToHexString(r.Data), r.Target == 0xEF))
            .ToDictionary(g => g.Key, g => g.Count());
        var told = service.Service<LogStore>().RequestCounts(CarModel.E90)
            .Where(c => c.Request[..2] is "17" or "18" or "22" || c.Addressing == "functional")
            .ToDictionary(c => (c.Request, c.Addressing == "functional"), c => c.Sent);

        Assert.Equal(received, told);
        Assert.Equal(2, told[("1A80", true)]);
        Assert.Equal(32, service.Service<LogStore>().RequestCounts(CarModel.E90).Single(c => c.Addressing == "functional").Ok);
    }

    [Fact]
    public async Task Vacio_tambien_se_puede_sacar_y_el_del_simulador_lo_dice()
    {
        await using var service = await RunningService.Start(configure: o => o with { Simulate = true });

        using var response = await service.Http.GetAsync("/api/connection/report");

        Assert.StartsWith("SIMULADO-informe-conexion-", response.Content.Headers.ContentDisposition!.FileNameStar, StringComparison.Ordinal);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains(DataOrigins.Notice, html, StringComparison.Ordinal);
        Assert.Contains("No se ha hecho ninguna.", html, StringComparison.Ordinal);
    }

    /// <summary>Si alguna vez saliera algo que no es una lectura, el informe es el sitio donde se vería.</summary>
    [Fact]
    public async Task Una_peticion_que_no_es_una_lectura_conocida_salta_a_la_vista()
    {
        await using var service = await RunningService.Start();
        service.Service<Database>().Write(c => c.Execute(
            """
            INSERT INTO telegram(at, address, addressing, request_hex, status, duration_ms)
            VALUES ('2026-12-01T10:00:00Z', 18, 'physical', '14FFFF', 'Ok', 12)
            """));

        var html = WebUtility.HtmlDecode(await service.Http.GetStringAsync("/api/connection/report"));

        Assert.Contains("1 NO son lecturas conocidas", html, StringComparison.Ordinal);
        Assert.Contains("14FFFF: NO es una lectura conocida", html, StringComparison.Ordinal);
    }
}
