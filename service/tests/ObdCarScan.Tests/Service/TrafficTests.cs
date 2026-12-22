using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Escaneos: solo a petición, solo parado, sin preguntar lo que no se documenta y sin perder módulos.</summary>
public sealed class TrafficTests
{
    private const ushort Speed = 0x000D;

    private static async Task<(RunningService, TestWindow)> Start(SimulatedCable? cable = null)
    {
        var service = await RunningService.Start(cable);
        var window = await service.OpenWindow();
        await service.Connect(window);
        return (service, window);
    }

    private static JsonElement Module(JsonElement scan, int address) =>
        scan.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("address").GetInt32() == address);

    [Fact]
    public async Task Hasta_que_el_usuario_escanea_solo_se_habla_con_la_DDE()
    {
        var (service, window) = await Start();
        await using var _1 = service;
        await using var _2 = window;
        await Task.Delay(2500);
        Assert.All(service.Cable.Requests, r => Assert.Equal(0x12, r.Target));

        await service.Scan(window);

        // La búsqueda general, una sola vez y después de comprobar la velocidad.
        var requests = service.Cable.Requests.ToList();
        var broadcast = Assert.Single(requests, r => r.Target == 0xEF);
        Assert.Contains(requests.TakeWhile(r => r != broadcast), r => r.Data is [0x2C, 0x10, ..]);
    }

    [Fact]
    public async Task A_cada_modulo_solo_se_le_pide_lo_que_documentan_sus_tablas()
    {
        var (service, window) = await Start();
        await using var _1 = service;
        await using var _2 = window;

        var scan = await service.Get($"/api/scans/{(await service.Scan(window)).GetProperty("scanId").GetInt64()}");

        var asked = service.Cable.Requests.ToLookup(r => r.Target, r => Convert.ToHexString(r.Data));
        // La DSC no describe memoria de información; el módulo 92 no se reconoce.
        Assert.DoesNotContain("222000", asked[0x29]);
        Assert.Contains("221001", asked[0x29]);
        Assert.Contains("222000", asked[0x40]);
        Assert.Equal(["1802FFFF"], asked[0x92]);
        Assert.Equal("not_requested", Module(scan, 0x29).GetProperty("infoStatus").GetString());
    }

    [Fact]
    public async Task Respuestas_repetidas_en_la_busqueda_no_rompen_el_escaneo()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        cable.Script = (target, data) => target != 0xEF
            ? null
            : [.. cable.Car.Ecus.SelectMany(e => new[]
            {
                SimulatedFrame.From(e.Address, 5, e.Respond(data)!), SimulatedFrame.From(e.Address, 60, e.Respond(data)!),
            })];
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        var done = await service.Scan(window);

        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");
        Assert.Equal(17, scan.GetProperty("modules").EnumerateArray().DistinctBy(m => m.GetProperty("address").GetInt32()).Count());
        Assert.Equal(17, scan.GetProperty("modules").GetArrayLength());
    }

    [Fact]
    public async Task Un_modulo_que_se_contradice_se_identifica_a_solas()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        cable.Script = (target, data) => target != 0xEF
            ? null
            :
            [
                .. cable.Car.Ecus.Select(e => SimulatedFrame.From(e.Address, 5, e.Respond(data)!)),
                SimulatedFrame.From(0x72, 60, SimulatedCar.Identification(1, 0x0001, "XX", new DateOnly(2001, 1, 1), 1)),
            ];
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        var done = await service.Scan(window);

        var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");
        Assert.Equal("frm_87", Module(scan, 0x72).GetProperty("sgbd").GetString());
        Assert.Contains(cable.Requests, r => r.Target == 0x72 && r.Data is [0x1A, 0x80]);
    }

    [Fact]
    public async Task Si_nadie_contesta_a_la_busqueda_general_se_pregunta_modulo_a_modulo()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        cable.Script = (target, _) => target == 0xEF ? [] : null;
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        var done = await service.Scan(window);

        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");
        // Los 15 del mapa; el 92, que no está en él, no se puede encontrar así.
        Assert.Equal(15, scan.GetProperty("modules").EnumerateArray().Count(m => m.GetProperty("status").GetString() == "ok"));
        Assert.NotEqual(JsonValueKind.Null, scan.GetProperty("problem").ValueKind);
    }

    [Fact]
    public async Task Sin_la_velocidad_no_se_escanea_salvo_que_el_usuario_confirme_que_esta_parado()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        // Una DDE que se identifica, pero no da valores.
        cable.Script = (target, data) => target == 0x12 && data[0] == 0x2C ? [SimulatedFrame.From(0x12, 2, 0x7F, 0x2C, 0x22)] : null;
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        var refused = await service.Scan(window);

        Assert.True(refused.GetProperty("needsStoppedConfirmation").GetBoolean());
        Assert.Contains("no se puede comprobar", refused.GetProperty("problem").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, refused.GetProperty("scanId").ValueKind);
        Assert.All(cable.Requests, r => Assert.Equal(0x12, r.Target));

        window.Forget();
        var confirmed = await service.Scan(window, new { modules = (string[]?)null, stoppedConfirmed = true });
        Assert.True(confirmed.GetProperty("complete").GetBoolean(), confirmed.ToString());
        Assert.Contains((await service.Get("/api/audit")).EnumerateArray(), a =>
            a.GetProperty("kind").GetString() == "escaneo iniciado"
            && a.GetProperty("detail").GetProperty("paradoSegunUsuario").GetBoolean());
    }

    /// <summary>Un coche que no arranca porque la DDE no tiene corriente se tiene que poder diagnosticar.</summary>
    [Fact]
    public async Task Con_la_DDE_muda_se_puede_leer_lo_demas_si_el_usuario_confirma_que_esta_parado()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        cable.Script = (target, data) => target switch
        {
            0x12 => [],
            0xEF => [.. cable.Car.Ecus.Where(e => e.Address != 0x12).Select(e => SimulatedFrame.From(e.Address, 5, e.Respond(data)!))],
            _ => null,
        };
        await using var service = await RunningService.Start(cable);
        await using var window = await service.OpenWindow();
        (await service.Send(HttpMethod.Post, "/api/session/connect", window, new { port = (string?)null })).EnsureSuccessStatusCode();
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));

        Assert.True((await service.Scan(window)).GetProperty("needsStoppedConfirmation").GetBoolean());
        window.Forget();
        var done = await service.Scan(window, new { modules = (string[]?)null, stoppedConfirmed = true });

        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");
        Assert.Equal("no_response", Module(scan, 0x12).GetProperty("status").GetString());
        Assert.Equal("ok", Module(scan, 0x40).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Con_el_contacto_quitado_un_escaneo_no_insiste()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar()) { IgnitionOn = false };
        await using var service = await RunningService.Start(cable);
        await using var window = await service.OpenWindow();
        (await service.Send(HttpMethod.Post, "/api/session/connect", window, new { port = (string?)null })).EnsureSuccessStatusCode();
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));
        cable.ClearRequests();

        var done = await service.Scan(window, new { modules = (string[]?)null, stoppedConfirmed = true });

        Assert.False(done.GetProperty("complete").GetBoolean());
        Assert.Contains("contacto", done.GetProperty("problem").GetString(), StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, done.GetProperty("scanId").ValueKind);
        // La búsqueda general y, a solas, el motor y la pasarela (con su reintento). A nadie más.
        Assert.All(cable.Requests, r => Assert.Contains(r.Target, new byte[] { 0xEF, 0x12, 0x00 }));
        Assert.InRange(cable.Requests.Count, 3, 7);
    }

    [Fact]
    public async Task Si_la_DDE_empieza_a_decir_que_se_mueve_ya_no_vale_la_palabra_del_usuario()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar()) { ResponseDelay = TimeSpan.FromMilliseconds(130) };
        var speaks = false;
        cable.Script = (target, data) => target != 0x12 || data[0] != 0x2C || speaks
            ? null
            : [SimulatedFrame.From(0x12, 2, 0x7F, 0x2C, 0x22)];
        cable.Car.Ecu(0x12).LiveRaw[Speed] = [0x14];
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        (await service.Send(HttpMethod.Post, "/api/scans", window, new { modules = (string[]?)null, stoppedConfirmed = true }))
            .EnsureSuccessStatusCode();
        await window.WaitFor("scan.progress", p => p.GetProperty("module").GetInt32() == 1, TimeSpan.FromSeconds(20));
        speaks = true;
        var done = await window.WaitFor("scan.done", _ => true, TimeSpan.FromSeconds(20));

        Assert.False(done.GetProperty("complete").GetBoolean());
        Assert.Contains("en marcha", done.GetProperty("problem").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task En_marcha_no_se_escanea_aunque_el_usuario_diga_que_esta_parado()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        cable.Car.Ecu(0x12).LiveRaw[Speed] = [0x1E];
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        var response = await service.Send(HttpMethod.Post, "/api/scans", window, new { modules = (string[]?)null, stoppedConfirmed = true });
        if (response.IsSuccessStatusCode)
        {
            // Todavía no se había leído la velocidad: la lee el propio escaneo.
            var done = await window.WaitFor("scan.done", _ => true, TimeSpan.FromSeconds(10));
            Assert.Contains("moviendo", done.GetProperty("problem").GetString(), StringComparison.Ordinal);
            Assert.False(done.GetProperty("needsStoppedConfirmation").GetBoolean());
        }

        Assert.All(cable.Requests, r => Assert.Equal(0x12, r.Target));
    }

    [Fact]
    public async Task Si_el_coche_arranca_a_mitad_del_escaneo_se_deja_de_preguntar()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar()) { ResponseDelay = TimeSpan.FromMilliseconds(130) };
        var (service, window) = await Start(cable);
        await using var _1 = service;
        await using var _2 = window;

        (await service.Send(HttpMethod.Post, "/api/scans", window)).EnsureSuccessStatusCode();
        await window.WaitFor("scan.progress", p => p.GetProperty("module").GetInt32() == 2, TimeSpan.FromSeconds(20));
        cable.Car.Ecu(0x12).LiveRaw[Speed] = [0x14]; // 20 km/h
        var done = await window.WaitFor("scan.done", _ => true, TimeSpan.FromSeconds(20));

        Assert.False(done.GetProperty("complete").GetBoolean());
        Assert.Contains("en marcha", done.GetProperty("problem").GetString(), StringComparison.Ordinal);
        // Lo último que se envió a otra centralita es anterior a saber que se movía.
        var requests = cable.Requests.ToList();
        var known = requests.FindLastIndex(r => r.Target != 0x12);
        Assert.True(requests.Count(r => r.Target == 0x72) == 0, "El FRM va al final y no debía llegarle nada.");
        Assert.True(known >= 0);
        var scan = (await service.Get("/api/scans"))[0];
        Assert.False(scan.GetProperty("complete").GetBoolean());
    }

    /// <summary>Con el coche callado, la vista en vivo no pregunta: lo hace la sesión, cada vez con más calma.</summary>
    [Fact]
    public async Task La_vista_en_vivo_no_insiste_a_un_coche_que_calla()
    {
        var (service, window) = await Start();
        await using var _1 = service;
        await using var _2 = window;
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT" } }))
            .EnsureSuccessStatusCode();
        await window.WaitFor("telemetry", t => t.GetProperty("values").EnumerateObject().Any(), TimeSpan.FromSeconds(10));

        service.Cable.IgnitionOn = false;
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));
        service.Cable.ClearRequests();
        await Task.Delay(5000);

        Assert.InRange(service.Cable.Requests.Count, 0, 3);
        Assert.All(service.Cable.Requests, r => Assert.Equal([0x1A, 0x80], r.Data));

        // Y sigue sola cuando el coche vuelve.
        service.Cable.IgnitionOn = true;
        window.Forget();
        await window.WaitFor("telemetry", t => t.GetProperty("values").EnumerateObject().Any(), TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Generar_el_perfil_despues_de_conectar_no_pregunta_nada_al_coche()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-perfil-").FullName;
        var path = Path.Combine(directory, "perfil.sqlite");
        await using var service = await RunningService.Start(profile: path);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        Assert.Equal(JsonValueKind.Null, (await service.Get("/api/parameters")).GetProperty("sgbd").ValueKind);
        var identified = service.Cable.Requests.Count(r => r.Data is [0x1A, 0x80]);

        File.Copy(DemoProfile.Path, path);
        service.Service<ObdCarScan.Service.Profiles.ProfileManager>().Load();
        await window.WaitFor("session", s => s.GetProperty("voltage").ValueKind == JsonValueKind.Number, TimeSpan.FromSeconds(15));

        Assert.Equal("d71n47c0", (await service.Get("/api/parameters")).GetProperty("sgbd").GetString());
        Assert.InRange(service.Cable.Requests.Count(r => r.Data is [0x1A, 0x80]), identified, identified + 1);
        Assert.All(service.Cable.Requests, r => Assert.Equal(0x12, r.Target));
    }
}
