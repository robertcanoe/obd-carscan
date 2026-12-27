using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Session;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>El F31 de punta a punta, y que sus datos no se mezclan con los del E90.</summary>
public sealed class TouringTests
{
    private static Task<RunningService> StartWith(CarModel plugged) =>
        RunningService.Start(new SimulatedCable(DemoProfile.CreateCar(plugged)));

    private static async Task<HttpResponseMessage> Choose(RunningService service, TestWindow window, string? id) =>
        await service.Send(HttpMethod.Put, "/api/car", window, new { id });

    private static async Task<string> Car(RunningService service) =>
        (await service.Get("/api/session")).GetProperty("car").GetProperty("id").GetString()!;

    [Fact]
    public async Task Al_conectar_un_F31_se_reconoce_y_se_lee_entero()
    {
        await using var service = await StartWith(CarModel.F31);
        await using var window = await service.OpenWindow();
        Assert.Equal("e90", await Car(service));

        await service.Connect(window);
        var change = await window.WaitFor("car", _ => true, TimeSpan.FromSeconds(5));

        Assert.True(change.GetProperty("recognized").GetBoolean());
        Assert.Equal("BMW 318d F31", change.GetProperty("car").GetProperty("name").GetString());
        Assert.Equal("f31", await Car(service));

        var done = await service.Scan(window);
        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var id = done.GetProperty("scanId").GetInt64();
        var scan = await service.Get($"/api/scans/{id}");
        Assert.Equal("f31", scan.GetProperty("car").GetProperty("id").GetString());
        var modules = scan.GetProperty("modules").EnumerateArray().ToList();
        Assert.Equal(14, modules.Count(m => m.GetProperty("status").GetString() == "ok"));
        Assert.All(modules.Where(m => m.GetProperty("status").GetString() == "ok"),
            m => Assert.NotEqual(JsonValueKind.Null, m.GetProperty("sgbd").ValueKind));
        var faults = modules.SelectMany(m => m.GetProperty("faults").ValueKind == JsonValueKind.Null
            ? [] : m.GetProperty("faults").EnumerateArray()).ToList();
        Assert.Equal(["24E200", "242000", "80402F", "804911", "B7F80F"],
            faults.Select(f => f.GetProperty("codeHex").GetString()).Order(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c == "24E200" ? 0 : 1));
        var glow = faults.Single(f => f.GetProperty("codeHex").GetString() == "242000");
        Assert.Equal("Prueba: bujía de precalentamiento del cilindro 1, circuito abierto", glow.GetProperty("title").GetString());
        Assert.Equal(6, glow.GetProperty("frequency").GetInt32());
        Assert.Equal(1, glow.GetProperty("urgency").GetInt32());
        Assert.Equal("active", glow.GetProperty("status").GetProperty("presence").GetString());
        Assert.Equal(148_190, glow.GetProperty("records")[1].GetProperty("mileageKm").GetInt32());
        Assert.Equal(148_320, scan.GetProperty("odometerKm").GetInt32());

        // La ficha, el filtro y los intervalos.
        var vehicle = await service.Get("/api/vehicle");
        Assert.Equal(148_320, vehicle.GetProperty("odometerKm").GetInt32());
        Assert.EndsWith("0002", vehicle.GetProperty("vinMasked").GetString(), StringComparison.Ordinal);
        var filter = (await service.Get("/api/filter")).GetProperty("values").EnumerateArray()
            .Single(v => v.GetProperty("name").GetString() == "IMRUP");
        Assert.Equal(8.4, filter.GetProperty("value").GetDouble(), 1);
        var intervals = await service.Get("/api/service");
        Assert.Contains("no lee los intervalos", intervals.GetProperty("unsupported").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, intervals.GetProperty("items").GetArrayLength());

        // Una centralita, con su memoria de información.
        var gateway = await service.Get("/api/modules/10");
        Assert.Equal("ZGW", gateway.GetProperty("summary").GetProperty("shortName").GetString());
        Assert.Equal("100001", gateway.GetProperty("info")[0].GetProperty("codeHex").GetString());

        // Los ficheros dicen de qué coche son y no llevan el bastidor.
        var report = await service.Http.GetAsync($"/api/scans/{id}/report");
        Assert.Contains("informe-f31-", report.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
        var html = await report.Content.ReadAsStringAsync();
        Assert.Contains("BMW 318d F31", html, StringComparison.Ordinal);
        Assert.Contains("Revisarla en la próxima visita al taller", html, StringComparison.Ordinal);
        Assert.DoesNotContain(SimulatedCar.DemoTouringVin, html, StringComparison.Ordinal);
        var csv = await service.Http.GetAsync($"/api/scans/{id}/csv");
        Assert.Contains("averias-f31-", csv.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
        Assert.Contains("804911", await csv.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Solo se ha leído, y con las formas de UDS (salvo la primera pregunta, que era para un E90).
        Assert.All(service.Cable.Requests, r => Assert.Equal(OperationClass.Read, HardLimits.Shape(r.Data)));
        Assert.All(service.Cable.Requests.Skip(1), r => Assert.True(r.Data[0] is 0x19 or 0x22, Convert.ToHexString(r.Data)));
        Assert.All(service.Cable.Requests, r => Assert.NotEqual(0xEF, r.Target));
    }

    [Fact]
    public async Task Cada_coche_tiene_sus_escaneos_su_libro_sus_paneles_y_sus_limites()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        (await service.Send(HttpMethod.Put, "/api/panels", window,
            new { panels = new[] { new { name = "El del E90", parameters = new[] { "INMOT" } } } })).EnsureSuccessStatusCode();
        (await service.Send(HttpMethod.Put, "/api/thresholds", window,
            new { thresholds = new[] { new { parameter = "ITOEL", minimum = (double?)null, maximum = 120.0 } } })).EnsureSuccessStatusCode();
        (await service.Send(HttpMethod.Post, "/api/maintenance/entries", window,
            new { date = "2026-12-01", km = 187_000, title = "Aceite del E90" })).EnsureSuccessStatusCode();

        (await Choose(service, window, "f31")).EnsureSuccessStatusCode();

        Assert.Equal("f31", await Car(service));
        // Del F31 no se sabe nada todavía, y así se dice.
        Assert.Equal(0, (await service.Get("/api/scans")).GetArrayLength());
        Assert.Equal(0, (await service.Get("/api/faults")).GetArrayLength());
        Assert.All((await service.Get("/api/modules")).GetProperty("modules").EnumerateArray(),
            m => Assert.Equal("not_scanned", m.GetProperty("state").GetString()));
        Assert.Equal(JsonValueKind.Null, (await service.Get("/api/vehicle")).GetProperty("odometerKm").ValueKind);
        Assert.False((await service.Get("/api/panels")).GetProperty("custom").GetBoolean());
        Assert.Equal(0, (await service.Get("/api/thresholds")).GetArrayLength());
        Assert.Equal(0, (await service.Get("/api/maintenance")).GetProperty("entries").GetArrayLength());

        // Ahora el cable está en el F31.
        service.Cable.Car = DemoProfile.CreateCar(CarModel.F31);
        await service.Connect(window);
        await service.Scan(window);
        (await service.Send(HttpMethod.Post, "/api/maintenance/entries", window,
            new { date = "2026-12-02", km = 148_000, title = "Aceite del F31" })).EnsureSuccessStatusCode();
        Assert.Equal(148_320, (await service.Get("/api/scans"))[0].GetProperty("odometerKm").GetInt32());

        (await Choose(service, window, "e90")).EnsureSuccessStatusCode();

        Assert.Equal(187_654, Assert.Single((await service.Get("/api/scans")).EnumerateArray()).GetProperty("odometerKm").GetInt32());
        Assert.Equal("El del E90", (await service.Get("/api/panels")).GetProperty("panels")[0].GetProperty("name").GetString());
        Assert.Equal("ITOEL", (await service.Get("/api/thresholds"))[0].GetProperty("parameter").GetString());
        Assert.Equal("Aceite del E90",
            Assert.Single((await service.Get("/api/maintenance")).GetProperty("entries").EnumerateArray()).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Los_valores_en_vivo_del_F31_se_leen_se_graban_y_se_exportan()
    {
        await using var service = await StartWith(CarModel.F31);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT", "ITOEL", "IPRDR" } }))
            .EnsureSuccessStatusCode();
        var sample = await window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("IPRDR", out _), TimeSpan.FromSeconds(10));

        Assert.InRange(sample.GetProperty("values").GetProperty("INMOT").GetDouble(), 700, 1000);
        Assert.Equal(91, sample.GetProperty("values").GetProperty("ITOEL").GetDouble(), 1);

        var started = await service.Send(HttpMethod.Post, "/api/recordings", window, new { name = "Prueba", parameters = new[] { "INMOT" } });
        started.EnsureSuccessStatusCode();
        await Task.Delay(1200);
        (await service.Send(HttpMethod.Post, "/api/recordings/current/stop", window)).EnsureSuccessStatusCode();
        var recording = Assert.Single((await service.Get("/api/recordings")).EnumerateArray());
        Assert.Equal("d72n47a0", recording.GetProperty("sgbd").GetString());
        Assert.True(recording.GetProperty("samples").GetInt32() > 0);
        var csv = await service.Http.GetAsync($"/api/recordings/{recording.GetProperty("id").GetInt64()}/csv");
        Assert.Contains("grabacion-f31-", csv.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);

        // Y no salen en el otro coche.
        (await Choose(service, window, "e90")).EnsureSuccessStatusCode();
        Assert.Equal(0, (await service.Get("/api/recordings")).GetArrayLength());
    }

    [Fact]
    public async Task No_se_cambia_de_coche_a_medias_ni_a_uno_desconocido()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await using var watching = await service.OpenWindow();
        await service.Connect(window);

        Assert.Equal(HttpStatusCode.BadRequest, (await Choose(service, window, "e46")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Choose(service, window, null)).StatusCode);
        // Una ventana que solo mira tampoco.
        Assert.False((await Choose(service, watching, "f31")).IsSuccessStatusCode);

        service.Cable.ResponseDelay = TimeSpan.FromMilliseconds(80);
        (await service.Send(HttpMethod.Post, "/api/scans", window)).EnsureSuccessStatusCode();
        await window.WaitFor("scan.progress", _ => true, TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.Conflict, (await Choose(service, window, "f31")).StatusCode);
        // Elegir el que ya está no molesta a nadie.
        Assert.Equal(HttpStatusCode.OK, (await Choose(service, window, "e90")).StatusCode);
        (await service.Send(HttpMethod.Delete, "/api/scans/current", window)).EnsureSuccessStatusCode();

        Assert.Equal("e90", await Car(service));
    }

    [Fact]
    public async Task Con_el_cierre_abierto_en_un_F31_tampoco_se_ofrece_ni_se_acepta_borrar()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar(CarModel.F31));
        await using var service = await RunningService.Start(
            cable, configure: o => o with { Simulate = true }, policy: OperationPolicy.Default(simulatedCable: true), writes: OpenWrites.Lock);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        cable.Car.EngineRunning = false;
        cable.Car.ChargerConnected = true;
        cable.ClearRequests();

        var operations = service.Service<OperationService>();
        foreach (var module in CarModel.F31.Modules)
        {
            Assert.Empty(operations.Available(module.Address));
            var refused = await service.Send(HttpMethod.Post, "/api/operations/prepare", window,
                new { operation = "clear-faults", module = module.Address.ToString("X2") });
            Assert.False(refused.IsSuccessStatusCode);
        }

        Assert.DoesNotContain(cable.Requests, r => HardLimits.Shape(r.Data) != OperationClass.Read);
        Assert.All(cable.Car.Ecus, e => Assert.Equal(0, e.ClearCount));
    }

    [Fact]
    public async Task En_un_F31_no_hay_nada_que_declarar_y_el_bastidor_no_sale_en_el_registro_exportado()
    {
        await using var service = await StartWith(CarModel.F31);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);

        var milestones = await service.Get("/api/milestones");
        Assert.Equal(0, milestones.GetProperty("checks").GetArrayLength());
        Assert.NotEqual(0, milestones.GetProperty("values").GetArrayLength());
        var declared = await service.Send(HttpMethod.Put, "/api/milestones/hito2", window,
            new { intervalsMatch = true, lampTestMatch = true, scanMatches = true, engineCodesMatch = true });
        Assert.Equal(HttpStatusCode.Conflict, declared.StatusCode);

        var export = await service.Http.GetStringAsync("/api/audit/export");
        var vin = SimulatedCar.DemoTouringVin;
        Assert.DoesNotContain(vin, export, StringComparison.Ordinal);
        Assert.DoesNotContain(Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(vin)), export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes(vin[^7..])), export, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("62F190", export, StringComparison.OrdinalIgnoreCase);
        var connection = await service.Http.GetStringAsync("/api/connection/report");
        Assert.Contains("BMW 318d F31", connection, StringComparison.Ordinal);
        Assert.Contains("y todas son lecturas conocidas", connection, StringComparison.Ordinal);
        Assert.DoesNotContain(vin, connection, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_cable_se_comprueba_tambien_en_el_F31()
    {
        await using var service = await StartWith(CarModel.F31);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var checks = service.Service<ObdCarScan.Service.Cable.CableCheckService>();
        checks.ShortRequests = 60;
        checks.LongRequests = 40;

        (await service.Send(HttpMethod.Post, "/api/cable-checks", window)).EnsureSuccessStatusCode();
        await window.WaitFor("cable.done", _ => true, TimeSpan.FromSeconds(30));

        var result = (await service.Get("/api/cable-checks"))[0].GetProperty("result");
        Assert.Equal("good", result.GetProperty("verdict").GetString());
        var series = result.GetProperty("series").EnumerateArray().ToList();
        Assert.Equal([60, 40], series.Select(s => s.GetProperty("answered").GetInt32()));
        Assert.All(series, s => Assert.Equal(0, s.GetProperty("changed").GetInt32()));
        // Mientras tanto se ha seguido mirando la velocidad.
        Assert.Contains(service.Cable.Requests, r => r.Data is [0x22, 0x52, 0x0D]);
        Assert.Equal(40, service.Cable.Requests.Count(r => r.Data is [0x22, 0xF1, 0x01]));
    }

    [Fact]
    public async Task Si_el_F31_se_pone_en_marcha_la_comprobacion_del_cable_para()
    {
        await using var service = await StartWith(CarModel.F31);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var checks = service.Service<ObdCarScan.Service.Cable.CableCheckService>();
        checks.ShortRequests = 5;
        checks.LongRequests = 100_000;
        (await service.Send(HttpMethod.Post, "/api/cable-checks", window)).EnsureSuccessStatusCode();
        await window.WaitFor("cable.progress", p => p.GetProperty("done").GetInt32() > 20, TimeSpan.FromSeconds(20));

        service.Cable.Car.Ecu(0x12).LiveRaw[0x520D] = [30];
        await window.WaitFor("cable.done", _ => true, TimeSpan.FromSeconds(20));

        var problem = (await service.Get("/api/cable-checks"))[0].GetProperty("result").GetProperty("problem").GetString();
        Assert.Contains("en marcha", problem, StringComparison.Ordinal);
    }
}
