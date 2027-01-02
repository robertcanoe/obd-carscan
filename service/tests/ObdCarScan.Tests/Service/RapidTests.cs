using System.Net;
using System.Text;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Session;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>El Škoda de punta a punta, con su adaptador, y que no se mezcla con los BMW.</summary>
public sealed class RapidTests
{
    private const byte Engine = ObdRequests.EngineAddress;

    private static async Task<HttpResponseMessage> Choose(RunningService service, TestWindow window, string id) =>
        await service.Send(HttpMethod.Put, "/api/car", window, new { id });

    /// <summary>El servicio con el Škoda elegido y sin los datos de BMW, que no le hacen falta.</summary>
    private static async Task<(RunningService Service, TestWindow Window)> Start(
        Action<SimulatedAdapter>? prepare = null, WriteLock? writes = null)
    {
        var service = await RunningService.Start(
            profile: Path.Combine(Path.GetTempPath(), "no-hay-perfil.sqlite"), writes: writes,
            configure: writes is null ? null : o => o with { Simulate = true });
        prepare?.Invoke(service.Adapter);
        var window = await service.OpenWindow();
        (await Choose(service, window, "rapid")).EnsureSuccessStatusCode();
        return (service, window);
    }

    private static List<JsonElement> List(JsonElement array) => [.. array.EnumerateArray()];

    /// <summary>Regresión: con el Škoda elegido, los interruptores del simulador cambiaban el BMW.</summary>
    [Fact]
    public async Task Los_interruptores_del_simulador_son_los_del_coche_que_se_ve()
    {
        await using var service = await RunningService.Start(configure: o => o with { Simulate = true });
        await using var window = await service.OpenWindow();
        (await Choose(service, window, "rapid")).EnsureSuccessStatusCode();
        await service.Connect(window);

        (await service.Send(HttpMethod.Put, "/api/simulator", window, new { engineRunning = false })).EnsureSuccessStatusCode();

        Assert.False((await service.Get("/api/simulator")).GetProperty("engineRunning").GetBoolean());
        Assert.False(service.Adapter.Car.EngineRunning);
        Assert.True(service.Cable.Car.EngineRunning);
        (await service.Send(HttpMethod.Put, "/api/simulator", window, new { chargerConnected = true })).EnsureSuccessStatusCode();
        await window.WaitFor("session", s => s.GetProperty("voltage").ValueKind == JsonValueKind.Number
            && Math.Abs(s.GetProperty("voltage").GetDouble() - 13.6) < 0.05, TimeSpan.FromSeconds(20));

        (await Choose(service, window, "e90")).EnsureSuccessStatusCode();
        Assert.True((await service.Get("/api/simulator")).GetProperty("engineRunning").GetBoolean());
    }

    private static string Text(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    [Fact]
    public async Task Se_conecta_y_se_lee_entero_sin_los_datos_de_BMW()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        Assert.False((await service.Get("/api/profile")).GetProperty("available").GetBoolean());

        await service.Connect(window);
        var done = await service.Scan(window);

        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var id = done.GetProperty("scanId").GetInt64();
        var scan = await service.Get($"/api/scans/{id}");
        Assert.Equal("Škoda Rapid 1.2 TSI", Text(scan.GetProperty("car"), "name"));
        var read = List(scan.GetProperty("modules")).Where(m => Text(m, "status") == "ok").ToDictionary(m => m.GetProperty("address").GetInt32());
        Assert.Equal([0x01, 0x03, 0x08, 0x09, 0x10, 0x15, 0x17, 0x19, 0x44, 0x5F], read.Keys.Order());
        Assert.Equal("9X090703 0A".Replace(" ", "", StringComparison.Ordinal), Text(read[0x03].GetProperty("identification"), "partNumber"));
        Assert.Equal("Frenos demo", Text(read[0x03].GetProperty("identification"), "name"));

        // Las averías del motor, con su texto y los datos del momento.
        var engine = List(read[Engine].GetProperty("faults"));
        Assert.Equal(["P0171", "P0302"], engine.Select(f => Text(f, "codeHex")));
        var lean = engine[0];
        Assert.Equal(("active", true), (Text(lean.GetProperty("status"), "presence"), lean.GetProperty("status").GetProperty("warningLamp").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, lean.GetProperty("original").ValueKind);
        Assert.False(lean.GetProperty("titleUntranslated").GetBoolean());
        Assert.DoesNotContain("sin texto", Text(lean, "title"), StringComparison.OrdinalIgnoreCase);
        var saved = List(lean.GetProperty("records")[0].GetProperty("values")).ToDictionary(v => Text(v, "name"), v => v.GetProperty("value").GetDouble());
        Assert.Equal(83, saved["Velocidad"]);
        Assert.Equal(2450, saved["Régimen del motor"]);
        Assert.Equal(74.1, saved["Carga del motor"]);
        Assert.Equal("pending", Text(engine[1].GetProperty("status"), "presence"));
        Assert.Contains("son de P0171", Text(engine[1], "detailProblem"), StringComparison.Ordinal);

        // Las de las demás, con el número que enseñan las herramientas de la marca y sin inventar qué significan.
        var body = Assert.Single(List(read[0x09].GetProperty("faults")));
        Assert.Equal("10099221", Text(body, "codeHex"));
        Assert.Equal("B1A1A 15, sin descripción pública", Text(body, "title"));
        Assert.Contains("no publica", Text(body, "hint"), StringComparison.Ordinal);
        Assert.Equal((7, 96_310), (body.GetProperty("frequency").GetInt32(), body.GetProperty("records")[0].GetProperty("mileageKm").GetInt32()));
        Assert.Contains("sin contrastar", Text(body, "detailProblem"), StringComparison.Ordinal);
        Assert.Equal("Sin descripción pública", Text(Assert.Single(List(read[0x03].GetProperty("faults"))), "title"));
        Assert.Empty(List(read[0x15].GetProperty("faults")));

        // Las que no contestan se dicen: no se sabe si no están o si no se pueden leer.
        var inventory = await service.Get("/api/modules");
        Assert.Contains("DSG", List(inventory.GetProperty("silent")).Select(s => s.GetString()));
        Assert.Equal(22 - 10, inventory.GetProperty("silent").GetArrayLength());

        var vehicle = await service.Get("/api/vehicle");
        Assert.StartsWith("TMB", Text(vehicle, "vinMasked"), StringComparison.Ordinal);
        Assert.DoesNotContain("QPRUEBA", Text(vehicle, "vinMasked"), StringComparison.Ordinal);
        Assert.Equal("obd2", Text(vehicle, "engineSgbd"));
        Assert.Contains("no publica", Text(await service.Get("/api/service"), "unsupported"), StringComparison.Ordinal);
        Assert.Contains("diésel", Text(await service.Get("/api/filter"), "missing"), StringComparison.Ordinal);

        // Todo lo que ha salido son lecturas, y el cable de los BMW no ha enviado nada.
        Assert.All(service.Adapter.Requests, r => Assert.True(ObdRequests.IsRead(r.Data), Convert.ToHexString(r.Data)));
        Assert.Empty(service.Cable.Requests);
        Assert.Equal((0, false), (service.Adapter.Repeated, service.Adapter.Searched));
    }

    [Fact]
    public async Task Los_informes_no_hablan_de_BMW_ni_llevan_el_bastidor()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        await service.Connect(window);
        var id = (await service.Scan(window)).GetProperty("scanId").GetInt64();

        foreach (var (path, file) in new[]
        {
            ($"/api/scans/{id}/report", "informe-rapid-"), ($"/api/scans/{id}/csv", "averias-rapid-"),
            ($"/api/scans/{id}/diff/{id}/report", "comparacion-rapid-"), ("/api/maintenance/report", ""),
            ("/api/connection/report", "informe-conexion-"), ("/api/audit/export", ""),
        })
        {
            var response = await service.Http.GetAsync(path);
            Assert.True(response.IsSuccessStatusCode, path);
            Assert.Contains(file, response.Content.Headers.ContentDisposition?.ToString() ?? "", StringComparison.Ordinal);
            var content = await response.Content.ReadAsStringAsync();
            // El de conexión sí explica qué cable necesita cada coche.
            Assert.DoesNotContain(path == "/api/connection/report" ? "Datos de BMW" : "BMW", content, StringComparison.Ordinal);
            Assert.DoesNotContain("DDE", content, StringComparison.Ordinal);
            Assert.DoesNotContain(SimulatedCar.DemoRapidVin, content, StringComparison.Ordinal);
            var hex = Convert.ToHexString(Encoding.ASCII.GetBytes(SimulatedCar.DemoRapidVin));
            Assert.DoesNotContain(hex, content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(hex[^14..], content, StringComparison.OrdinalIgnoreCase);
        }

        var connection = await service.Http.GetStringAsync("/api/connection/report");
        Assert.Contains("y todas son lecturas conocidas", connection, StringComparison.Ordinal);
        Assert.Contains("OBDLink EX r2.7.1", connection, StringComparison.Ordinal);
        var report = await service.Http.GetStringAsync($"/api/scans/{id}/report");
        Assert.Contains("P0171", report, StringComparison.Ordinal);
        Assert.Contains("No contestan", report, StringComparison.Ordinal);
    }

    /// <summary>
    /// Regresión: el informe de conexión contaba lo enviado a cualquier coche, y llamaba cable al adaptador. Es lo que se envía para
    /// pedir ayuda: lo de otro coche confunde.
    /// </summary>
    [Fact]
    public async Task El_informe_de_conexion_de_cada_coche_solo_habla_de_el()
    {
        await using var service = await RunningService.Start(configure: o => o with { Simulate = true });
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        (await Choose(service, window, "rapid")).EnsureSuccessStatusCode();
        await service.WaitForState("connected", TimeSpan.FromSeconds(10));
        await service.Scan(window);

        var rapid = WebUtility.HtmlDecode(await service.Http.GetStringAsync("/api/connection/report"));
        Assert.Contains("22 F1 87", rapid, StringComparison.Ordinal);
        Assert.DoesNotContain("1A 80", rapid, StringComparison.Ordinal);
        Assert.DoesNotContain("Variante", rapid, StringComparison.Ordinal);
        Assert.Contains("Comprobaciones del adaptador", rapid, StringComparison.Ordinal);
        Assert.Contains("Fallo del adaptador", rapid, StringComparison.Ordinal);
        Assert.DoesNotContain("el propio cable", rapid, StringComparison.Ordinal);

        (await Choose(service, window, "e90")).EnsureSuccessStatusCode();
        var e90 = WebUtility.HtmlDecode(await service.Http.GetStringAsync("/api/connection/report"));
        Assert.Contains("1A 80", e90, StringComparison.Ordinal);
        Assert.Contains("Variante", e90, StringComparison.Ordinal);
        Assert.DoesNotContain("22 F1 87", e90, StringComparison.Ordinal);
        Assert.Contains("Comprobaciones del cable", e90, StringComparison.Ordinal);

        var cars = (await service.Get("/api/audit/export")).GetProperty("telegrams").EnumerateArray().Select(t => Text(t, "car")).Distinct();
        Assert.Equal(["e90", "rapid"], cars.Order());
    }

    [Fact]
    public async Task En_vivo_solo_se_ofrece_y_se_lee_lo_que_tiene_el_motor()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        await service.Connect(window);

        var catalog = await service.Get("/api/parameters");
        var names = List(catalog.GetProperty("parameters")).ToDictionary(p => Text(p, "name"));
        Assert.Contains("PID_0C", names.Keys);
        // El motor simulado no dice tener la temperatura del aceite.
        Assert.DoesNotContain("PID_5C", names.Keys);
        Assert.Equal(("Régimen del motor", "rpm"), (Text(names["PID_0C"], "label"), Text(names["PID_0C"], "unit")));
        Assert.Equal(JsonValueKind.Null, names["PID_0C"].GetProperty("original").ValueKind);
        var panels = List((await service.Get("/api/panels")).GetProperty("panels"));
        Assert.Equal(["Motor", "Turbo y admisión", "Mezcla y encendido"], panels.Select(p => Text(p, "name")));
        Assert.All(panels.SelectMany(p => List(p.GetProperty("parameters"))), p => Assert.Contains(p.GetString()!, names.Keys));

        var wanted = List(panels[0].GetProperty("parameters")).Select(p => p.GetString()!).ToArray();
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = wanted })).EnsureSuccessStatusCode();
        var sample = await window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("PID_0C", out JsonElement _), TimeSpan.FromSeconds(10));
        var values = sample.GetProperty("values");
        Assert.All(wanted, n => Assert.True(values.TryGetProperty(n, out JsonElement value) && value.ValueKind == JsonValueKind.Number, n));
        Assert.InRange(values.GetProperty("PID_0C").GetDouble(), 740, 780);
        Assert.Equal(90, values.GetProperty("PID_05").GetDouble());
        var session = await service.Session();
        Assert.InRange(session.GetProperty("voltage").GetDouble(), 13.9, 14.3);
        Assert.Equal(0, session.GetProperty("speed").GetDouble());
        var refused = await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "PID_5C" } });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);

        // Una grabación sin haber escaneado queda en el coche de ese bastidor, y el escaneo de después, en el mismo.
        (await service.Send(HttpMethod.Post, "/api/recordings", window, new { name = "Ralentí", parameters = new[] { "PID_0C" } })).EnsureSuccessStatusCode();
        await Task.Delay(700);
        (await service.Send(HttpMethod.Post, "/api/recordings/current/stop", window)).EnsureSuccessStatusCode();
        await service.Scan(window);
        var vehicles = service.Service<ObdCarScan.Service.Storage.Database>().Read(c =>
        {
            using var command = c.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM vehicle WHERE model = 'rapid'";
            return (long)command.ExecuteScalar()!;
        });
        Assert.Equal(1, vehicles);
        var recording = Assert.Single(List(await service.Get("/api/recordings")));
        var csv = await service.Http.GetAsync($"/api/recordings/{recording.GetProperty("id").GetInt64()}/csv");
        Assert.Contains("grabacion-rapid-", csv.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
        Assert.Contains("Régimen del motor (PID_0C) [rpm]", await csv.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Regresión: viendo otro coche, el fichero salía a nombre de ese.
        (await Choose(service, window, "e90")).EnsureSuccessStatusCode();
        var id = recording.GetProperty("id").GetInt64();
        Assert.Equal("rapid", Text((await service.Get($"/api/recordings/{id}")).GetProperty("car"), "id"));
        csv = await service.Http.GetAsync($"/api/recordings/{id}/csv");
        Assert.Contains("grabacion-rapid-", csv.Content.Headers.ContentDisposition!.ToString(), StringComparison.Ordinal);
        Assert.Contains("# Coche: Škoda Rapid 1.2 TSI", await csv.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Si_contesta_otro_coche_se_suelta_y_no_se_guarda_nada()
    {
        var (service, window) = await Start(a => a.Car.Ecu(Engine).Vin = "WBAQIO000PRUEBA09");
        await using var _ = service;
        await using var __ = window;

        (await service.Send(HttpMethod.Post, "/api/session/connect", window, new { port = (string?)null })).EnsureSuccessStatusCode();

        await service.WaitForState("no_cable", TimeSpan.FromSeconds(10));
        var session = await service.Session();
        Assert.Contains("no es un Škoda Rapid", Text(session, "problem"), StringComparison.Ordinal);
        Assert.False(session.GetProperty("wantsConnection").GetBoolean());
        // Ni se insiste ni queda nada suyo.
        var asked = service.Adapter.Requests.Count;
        await Task.Delay(600);
        Assert.Equal(asked, service.Adapter.Requests.Count);
        Assert.Equal(0, (await service.Get("/api/scans")).GetArrayLength());
        Assert.False((await service.Get("/api/parameters")).GetProperty("available").GetBoolean());
        Assert.DoesNotContain("PRUEBA09", await service.Http.GetStringAsync("/api/audit/export"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cada_problema_de_conexion_se_cuenta_como_lo_que_es()
    {
        var (service, window) = await Start(a => a.InCar = false);
        await using var _ = service;
        await using var __ = window;
        Task Press() => service.Send(HttpMethod.Post, "/api/session/connect", window, new { port = (string?)null });

        // Solo en el USB.
        await Press();
        await service.WaitForState("cable_ready", TimeSpan.FromSeconds(10));
        Assert.Contains("no le llega corriente", Text(await service.Session(), "problem"), StringComparison.Ordinal);

        // En el coche, con el contacto quitado.
        service.Adapter.InCar = true;
        service.Adapter.IgnitionOn = false;
        await Press();
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));
        Assert.Equal("OBDLink EX r2.7.1", Text((await service.Session()).GetProperty("adapter"), "name"));
        Assert.Equal(JsonValueKind.Null, (await service.Session()).GetProperty("adapter").GetProperty("warning").ValueKind);

        // Sin llegar a la red del coche, con uno de los que el fabricante dice que pueden fallar.
        service.Adapter.IgnitionOn = true;
        service.Adapter.Deaf = true;
        service.Adapter.Serial = "223230440701";
        await Press();
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));
        Assert.Contains("en su red no le contesta nadie", Text(await service.Session(), "problem"), StringComparison.Ordinal);
        Assert.Contains("El fabricante reconoce un fallo", Text(await service.Session(), "problem"), StringComparison.Ordinal);

        // Y cuando todo está bien, se conecta.
        service.Adapter.Deaf = false;
        await service.Connect(window);
        Assert.Equal(JsonValueKind.Null, (await service.Session()).GetProperty("problem").ValueKind);

        service.Adapter.Unplugged = true;
        await service.WaitForState("no_cable", TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("OBDLink EX r2.7.1", "223230440700", false)]
    [InlineData("OBDLink EX r2.7.1", "223230440701", true)]
    [InlineData("OBDLink EX r2.7.0", "223230440701", false)]
    [InlineData("OBDLink SX r2.7.1", "223230440701", false)]
    [InlineData("OBDLink EX r2.7.1", null, false)]
    [InlineData(null, null, false)]
    public void Solo_se_avisa_del_fallo_en_los_adaptadores_que_dice_el_fabricante(string? device, string? serial, bool warns) =>
        Assert.Equal(warns, AdapterView.From(new ObdCarScan.Engine.AdapterIdentity("STN2232 v5.12.4", device, serial)).Warning is not null);

    [Fact]
    public async Task Con_el_coche_en_marcha_solo_se_habla_con_el_motor()
    {
        var (service, window) = await Start(a => a.Car = SimulatedCar.CreateDemo(CarModel.Rapid)
            .With(new SimulatedEcu(Engine, null)
            {
                Protocol = DiagnosticProtocol.Obd, Vin = SimulatedCar.DemoRapidVin, Values = new Dictionary<string, double> { ["PID_0D"] = 42 },
            }));
        await using var _ = service;
        await using var __ = window;
        await service.Connect(window);

        var done = await service.Scan(window);

        Assert.False(done.GetProperty("complete").GetBoolean());
        Assert.Contains("se está moviendo", Text(done, "problem"), StringComparison.Ordinal);
        Assert.All(service.Adapter.Requests, r =>
        {
            Assert.Equal(Engine, r.Target);
            Assert.True(r.Data is [0x01, ..] or [0x09, 0x02], Convert.ToHexString(r.Data));
        });
    }

    [Fact]
    public async Task Los_BMW_y_el_Skoda_no_se_mezclan()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        var sent = service.Cable.Requests.Count;

        (await Choose(service, window, "rapid")).EnsureSuccessStatusCode();
        // Es otro cable: se ha soltado el de antes, y del Škoda no hay nada.
        Assert.Equal("no_cable", Text(await service.Session(), "state"));
        Assert.Equal(0, (await service.Get("/api/scans")).GetArrayLength());
        await service.Connect(window);
        await service.Scan(window);
        Assert.Equal(3, (await service.Get("/api/modules/09")).GetProperty("summary").GetProperty("address").GetInt32() / 3);
        Assert.Equal(sent, service.Cable.Requests.Count);
        var asked = service.Adapter.Requests.Count;

        (await Choose(service, window, "e90")).EnsureSuccessStatusCode();
        await service.Connect(window);
        Assert.Equal("BMW 320d E90", Text((await service.Get("/api/session")).GetProperty("car"), "name"));
        Assert.Equal(187_654, Assert.Single(List(await service.Get("/api/scans"))).GetProperty("odometerKm").GetInt32());
        Assert.Equal(asked, service.Adapter.Requests.Count);
    }

    [Fact]
    public async Task Con_el_cierre_abierto_tampoco_se_ofrece_ni_se_acepta_borrar()
    {
        var (service, window) = await Start(writes: OpenWrites.Lock);
        await using var _ = service;
        await using var __ = window;
        await service.Connect(window);
        await service.Scan(window);
        service.Adapter.ClearRequests();

        foreach (var module in CarModel.Rapid.Modules)
        {
            Assert.Empty(service.Service<OperationService>().Available(module.Address));
            var refused = await service.Send(HttpMethod.Post, "/api/operations/prepare", window,
                new { operation = "clear-faults", module = module.Address.ToString("X2") });
            Assert.False(refused.IsSuccessStatusCode);
        }

        Assert.All(service.Adapter.Requests, r => Assert.True(ObdRequests.IsRead(r.Data)));
        Assert.All(service.Adapter.Car.Ecus, e => Assert.Equal(0, e.ClearCount));
    }

    [Fact]
    public async Task El_adaptador_se_comprueba_como_el_cable()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        await service.Connect(window);
        var checks = service.Service<ObdCarScan.Service.Cable.CableCheckService>();
        checks.ShortRequests = 60;
        checks.LongRequests = 40;
        async Task<JsonElement> Check()
        {
            (await service.Send(HttpMethod.Post, "/api/cable-checks", window)).EnsureSuccessStatusCode();
            await window.WaitFor("cable.done", _ => true, TimeSpan.FromSeconds(30));
            return (await service.Get("/api/cable-checks"))[0].GetProperty("result");
        }

        var good = await Check();
        Assert.Equal(("good", "obd"), (Text(good, "verdict"), Text(good, "kind")));
        Assert.Equal([60, 40], List(good.GetProperty("series")).Select(s => s.GetProperty("answered").GetInt32()));
        Assert.StartsWith("El adaptador comunica bien", Text(good, "summary"), StringComparison.Ordinal);
        Assert.Equal("OBDLink EX r2.7.1", Text(good.GetProperty("cable"), "product"));

        service.Adapter.IgnitionOn = false;
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(20));
        var silent = await Check();
        Assert.Equal("car_silent", Text(silent, "verdict"));
        Assert.DoesNotContain("DCAN", Text(silent, "summary"), StringComparison.Ordinal);

        service.Adapter.InCar = false;
        var alone = await Check();
        Assert.Equal("no_echo", Text(alone, "verdict"));
        Assert.Contains("no le llega corriente", Text(alone, "summary"), StringComparison.Ordinal);
    }
}
