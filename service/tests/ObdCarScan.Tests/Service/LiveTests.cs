using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Fase 3: datos en vivo, paneles, grabación, límites y modo de conducción.</summary>
public sealed class LiveTests
{
    private const ushort SpeedId = 0x000D;
    private const ushort DpfPressureId = 0x0424;
    private const ushort RegenerationBlockedId = 0x03EE;

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task Subscribe(RunningService service, TestWindow window, params string[] parameters) =>
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters })).EnsureSuccessStatusCode();

    private static Task<JsonElement> Sample(TestWindow window, string parameter) => window.WaitFor(
        "telemetry", d => d.GetProperty("values").TryGetProperty(parameter, out _), TimeSpan.FromSeconds(15));

    [Fact]
    public async Task El_catalogo_es_el_de_la_variante_y_sus_escalas_cambian()
    {
        foreach (var (sgbd, index, expected) in new[]
        {
            ("d71n47c0", (ushort)0x0040, -542.23), // 10000 × 0,045777 − 1000
            ("d70n47b0", (ushort)0x0041, 10_000.0),
        })
        {
            var car = DemoProfile.CarWithEngine(sgbd, index);
            car.Ecu(0x12).LiveRaw[DpfPressureId] = [0x27, 0x10];
            await using var service = await RunningService.Start(new SimulatedCable(car));
            await using var window = await service.OpenWindow();
            await service.Connect(window);

            var catalog = await service.Get("/api/parameters");
            Assert.True(catalog.GetProperty("available").GetBoolean());
            Assert.Equal(sgbd, catalog.GetProperty("sgbd").GetString());
            var pressure = catalog.GetProperty("parameters").EnumerateArray()
                .Single(p => p.GetProperty("name").GetString() == "IPDIP");
            Assert.Equal("hPa", pressure.GetProperty("unit").GetString());
            Assert.Equal(JsonValueKind.Null, pressure.GetProperty("validatedAt").ValueKind);

            await Subscribe(service, window, "IPDIP");
            var sample = await Sample(window, "IPDIP");
            Assert.Equal(expected, sample.GetProperty("values").GetProperty("IPDIP").GetDouble(), 2);
        }
    }

    [Fact]
    public async Task Con_una_revision_provisional_no_hay_catalogo()
    {
        await using var service = await RunningService.Start(new SimulatedCable(DemoProfile.CarWithEngine("d71n47a0", 0x0011)));
        await using var window = await service.OpenWindow();
        await service.Connect(window);

        var catalog = await service.Get("/api/parameters");
        Assert.False(catalog.GetProperty("available").GetBoolean());
        Assert.Contains("provisional", catalog.GetProperty("problem").GetString());
        Assert.Empty(catalog.GetProperty("parameters").EnumerateArray());

        var response = await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT" } });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Lee_24_parametros_por_peticion_y_mide_la_frecuencia()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var others = (await service.Get("/api/parameters")).GetProperty("parameters").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString()!)
            .Where(n => n is not ("IUBAT2" or "OBD_PID0D_VehV_vSens"))
            .ToList();

        var tooMany = await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = others.Take(23) });
        Assert.Equal(HttpStatusCode.Conflict, tooMany.StatusCode);
        Assert.Contains("24", (await tooMany.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        service.Cable.ClearRequests();
        await Subscribe(service, window, [.. others.Take(22)]);
        var sample = await window.WaitFor("telemetry",
            d => d.GetProperty("rate").ValueKind == JsonValueKind.Number, TimeSpan.FromSeconds(15));

        Assert.Equal(24, sample.GetProperty("values").EnumerateObject().Count());
        Assert.True(sample.GetProperty("rate").GetDouble() > 0);
        // 2C 10 y 24 identificadores de 2 bytes en una sola petición; después solo se relee.
        Assert.Contains(service.Cable.Requests, r => r.Target == 0x12 && r.Data is [0x2C, 0x10, ..] && r.Data.Length == 50);
        Assert.Contains(service.Cable.Requests, r => r.Target == 0x12 && r.Data is [0x2C, 0x10]);
    }

    [Fact]
    public async Task Tras_un_escaneo_la_lista_en_vivo_se_vuelve_a_definir()
    {
        // El escaneo define en la DDE el kilometraje (4 bytes), lo mismo que ocupan la tensión, la velocidad
        // y este estado: releer sin redefinir daría valores falsos (por ejemplo, 221 km/h).
        var car = DemoProfile.CreateCar();
        car.Ecu(0x12).LiveRaw[RegenerationBlockedId] = [0x01];
        await using var service = await RunningService.Start(new SimulatedCable(car));
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await Subscribe(service, window, "ISRBF");
        await Sample(window, "ISRBF");

        await service.Scan(window);
        var values = (await Sample(window, "ISRBF")).GetProperty("values");

        Assert.Equal(1, values.GetProperty("ISRBF").GetDouble());
        Assert.Equal(0, values.GetProperty("OBD_PID0D_VehV_vSens").GetDouble());
        Assert.InRange(values.GetProperty("IUBAT2").GetDouble(), 13_000, 14_500);
    }

    [Fact]
    public async Task La_grabacion_sigue_sin_ventana_y_se_reabre_con_marcas_y_CSV()
    {
        await using var service = await RunningService.Start();
        var window = await service.OpenWindow();
        await service.Connect(window);
        await Subscribe(service, window, "INMOT");
        await Sample(window, "INMOT");

        var started = await Body(await service.Send(HttpMethod.Post, "/api/recordings", window, new { name = "Prueba" }));
        var id = started.GetProperty("id").GetInt64();
        Assert.Equal("INMOT", Assert.Single(started.GetProperty("channels").EnumerateArray()).GetProperty("parameter").GetString());

        await window.DisposeAsync();
        await Task.Delay(1800);
        var before = await Samples();
        await Task.Delay(1500);
        var after = await Samples();
        Assert.True(before > 0 && after > before, $"Sin ventana no ha seguido grabando: {before} → {after}");

        await using var second = await service.OpenWindow();
        var state = (await service.Get("/api/session")).GetProperty("recording");
        Assert.Equal(id, state.GetProperty("id").GetInt64());
        (await service.Send(HttpMethod.Post, "/api/recordings/current/markers", second, new { label = "=2+2" }))
            .EnsureSuccessStatusCode();
        (await service.Send(HttpMethod.Post, "/api/recordings/current/stop", second)).EnsureSuccessStatusCode();

        var detail = await service.Get($"/api/recordings/{id}");
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("summary").GetProperty("stoppedAt").ValueKind);
        Assert.Equal("=2+2", Assert.Single(detail.GetProperty("markers").EnumerateArray()).GetProperty("label").GetString());
        Assert.Equal("rpm", detail.GetProperty("channels")[0].GetProperty("unit").GetString());

        var data = await service.Get($"/api/recordings/{id}/data");
        Assert.Equal(data.GetProperty("t").GetArrayLength(), data.GetProperty("series")[0].GetArrayLength());
        Assert.True(data.GetProperty("t").GetArrayLength() > 0);

        var csv = await service.Http.GetStringAsync($"/api/recordings/{id}/csv");
        Assert.Contains("# Variante de la DDE: d71n47c0", csv);
        Assert.Contains("(INMOT) [rpm]", csv);
        Assert.Contains("'=2+2", csv); // Sin fórmulas que una hoja de cálculo pueda ejecutar.
        Assert.Matches(@"\n\d+,\d{3};", csv); // Coma decimal.

        async Task<int> Samples() => (await service.Get("/api/recordings"))[0].GetProperty("samples").GetInt32();
    }

    /// <summary>
    /// Regresión: al atrasarse una hora el reloj (por ejemplo, al sincronizarse), los valores en vivo se quedaban parados una
    /// hora.
    /// </summary>
    [Fact]
    public async Task Si_se_atrasa_el_reloj_se_sigue_leyendo_y_la_grabacion_termina()
    {
        var time = new ShiftedTime();
        await using var service = await RunningService.Start(time: time);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await Subscribe(service, window, "INMOT");
        (await service.Send(HttpMethod.Post, "/api/recordings", window, new { })).EnsureSuccessStatusCode();
        await Task.Delay(500);
        Assert.NotEqual(JsonValueKind.Null, (await service.Get("/api/session")).GetProperty("recording").ValueKind);

        window.Forget();
        time.Shift(TimeSpan.FromHours(-1));

        var ended = await window.WaitFor("recording", r => r.GetProperty("current").ValueKind == JsonValueKind.Null,
            TimeSpan.FromSeconds(5));
        Assert.Contains("hora del ordenador", ended.GetProperty("reason").GetString(), StringComparison.Ordinal);
        window.Forget();
        var sample = await window.WaitFor("telemetry", s => s.GetProperty("problem").ValueKind == JsonValueKind.Null,
            TimeSpan.FromSeconds(5));
        Assert.True(sample.GetProperty("values").TryGetProperty("INMOT", out _));
        await service.Scan(window);
    }

    [Fact]
    public async Task Una_hora_de_grabacion_se_abre_deprisa_sin_perder_picos_ni_huecos()
    {
        await using var service = await RunningService.Start();
        var store = service.Service<RecordingStore>();
        var vehicle = service.Service<ScanStore>().CurrentOrNew();
        var channels = Enumerable.Range(0, 6).Select(c => new RecordingChannel($"P{c}", "u", $"Canal {c}")).ToList();
        var id = store.Create(vehicle.Id, "Una hora", DateTimeOffset.UtcNow, "d71n47c0", channels);
        // 10 lecturas por segundo durante una hora, con un pico y 10 s sin datos.
        var samples = Enumerable.Range(0, 36_000)
            .Where(i => i is < 6000 or >= 6100)
            .Select(i => new StoredSample(i * 100L,
                [.. Enumerable.Range(0, 6).Select(c => c == 0 && i == 12_345 ? 9999f : c + (i % 50))]))
            .ToList();
        store.Add(id, samples);
        store.Stop(id, DateTimeOffset.UtcNow.AddHours(1));

        var clock = Stopwatch.StartNew();
        var data = await service.Get($"/api/recordings/{id}/data?points=3000");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {clock.Elapsed}");

        var first = data.GetProperty("series")[0].EnumerateArray().ToList();
        Assert.InRange(first.Count, 1000, 3100);
        Assert.Contains(first, v => v.ValueKind == JsonValueKind.Number && v.GetDouble() == 9999);
        Assert.Contains(first, v => v.ValueKind == JsonValueKind.Null);

        var zoom = await service.Get($"/api/recordings/{id}/data?fromMs=0&toMs=60000&points=3000");
        Assert.Equal(601, zoom.GetProperty("t").GetArrayLength()); // Ampliado ya no hace falta reducir.
    }

    [Fact]
    public void Las_cifras_de_cada_canal_salen_de_todas_sus_lecturas_y_no_de_las_que_se_dibujan()
    {
        var samples = Enumerable.Range(0, 1000).Select(i => new StoredSample(i * 100, [i, i % 2 == 0 ? float.NaN : 4, float.NaN])).ToList();

        var data = Downsampler.Reduce(samples, 3, 100);

        Assert.True(data.T.Count < 250);
        Assert.Equal(new ChannelStats(0, 499.5, 999, 1000), data.Stats[0]);
        Assert.Equal(new ChannelStats(4, 4, 4, 500), data.Stats[1]);
        Assert.Null(data.Stats[2]);
        Assert.Equal([null, null], Downsampler.Reduce([], 2, 100).Stats);
    }

    [Fact]
    public void La_reduccion_conserva_extremos_y_huecos()
    {
        var samples = new List<StoredSample>
        {
            new(0, [1]), new(100, [5]), new(200, [-3]), new(300, [2]), new(5000, [7]), new(5100, [float.NaN]),
        };

        var data = Downsampler.Reduce(samples, 1, 2);

        Assert.Contains(5.0, data.Series[0]);
        Assert.Contains(-3.0, data.Series[0]);
        Assert.Contains(7.0, data.Series[0]);
        var gap = data.Series[0].ToList().IndexOf(null);
        Assert.True(gap > 0 && data.T[gap] < 5000, "Falta el hueco de la pausa.");
    }

    [Fact]
    public async Task Los_limites_los_pones_tu_y_avisan_una_vez()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        Assert.Empty((await service.Get("/api/thresholds")).EnumerateArray()); // Ninguno de fábrica.

        var invalid = await service.Send(HttpMethod.Put, "/api/thresholds", window,
            new { thresholds = new[] { new { parameter = "INMOT", minimum = (double?)900, maximum = (double?)800 } } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        await Subscribe(service, window, "INMOT");
        await Sample(window, "INMOT");
        (await service.Send(HttpMethod.Post, "/api/recordings", window, new { })).EnsureSuccessStatusCode();
        (await service.Send(HttpMethod.Put, "/api/thresholds", window,
            new { thresholds = new[] { new { parameter = "INMOT", minimum = (double?)null, maximum = (double?)500 } } }))
            .EnsureSuccessStatusCode();

        var alert = await window.WaitFor("alert", _ => true, TimeSpan.FromSeconds(10));
        Assert.Equal("max", alert.GetProperty("kind").GetString());
        Assert.Equal(500, alert.GetProperty("limit").GetDouble());
        Assert.True(alert.GetProperty("value").GetDouble() > 500);
        await Assert.ThrowsAsync<TimeoutException>(() => window.WaitFor("alert", _ => true, TimeSpan.FromSeconds(1.5)));
        Assert.Equal(1, (await service.Get("/api/recordings"))[0].GetProperty("markers").GetInt32());
    }

    [Fact]
    public async Task En_movimiento_no_se_escanea()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x12).LiveRaw[SpeedId] = [30];
        await using var service = await RunningService.Start(new SimulatedCable(car));
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await window.WaitFor("session", d => d.GetProperty("moving").GetBoolean(), TimeSpan.FromSeconds(10));

        var refused = await service.Send(HttpMethod.Post, "/api/scans", window);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("moviendo", (await refused.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
        Assert.Empty((await service.Get("/api/scans")).EnumerateArray());

        car.Ecu(0x12).LiveRaw[SpeedId] = [0];
        await window.WaitFor("session", d => !d.GetProperty("moving").GetBoolean(), TimeSpan.FromSeconds(10));
        var done = await service.Scan(window);
        Assert.True(done.GetProperty("complete").GetBoolean());
    }

    [Fact]
    public async Task Sin_velocidad_leida_el_escaneo_la_comprueba_antes_de_empezar()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x12).LiveRaw[SpeedId] = [30];
        await using var service = await RunningService.Start(new SimulatedCable(car));
        await using var window = await service.OpenWindow();
        await service.Connect(window);

        // Justo tras conectar puede que todavía no se haya leído la velocidad: o se rechaza la petición o el
        // trabajo se detiene antes de leer nada. En ningún caso se guarda un escaneo.
        var response = await service.Send(HttpMethod.Post, "/api/scans", window);
        if (response.StatusCode != HttpStatusCode.Conflict)
        {
            var jobId = (await Body(response)).GetProperty("jobId").GetString();
            var done = await window.WaitFor("scan.done", d => d.GetProperty("jobId").GetString() == jobId,
                TimeSpan.FromSeconds(20));
            Assert.Contains("moviendo", done.GetProperty("problem").GetString());
        }

        Assert.Empty((await service.Get("/api/scans")).EnumerateArray());
    }

    [Fact]
    public async Task Los_paneles_se_guardan_ordenan_y_restauran()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();

        var defaults = await service.Get("/api/panels");
        Assert.False(defaults.GetProperty("custom").GetBoolean());
        Assert.Equal(["Motor", "Turbo", "Filtro de partículas"],
            defaults.GetProperty("panels").EnumerateArray().Select(p => p.GetProperty("name").GetString()));

        var mine = new[]
        {
            new { name = "Turbo", parameters = new[] { "IPLAD", "SPLAD" } },
            new { name = "Mío", parameters = new[] { "INMOT" } },
        };
        (await service.Send(HttpMethod.Put, "/api/panels", window, new { panels = mine })).EnsureSuccessStatusCode();
        var saved = await service.Get("/api/panels");
        Assert.True(saved.GetProperty("custom").GetBoolean());
        Assert.Equal(["Turbo", "Mío"], saved.GetProperty("panels").EnumerateArray().Select(p => p.GetProperty("name").GetString()));

        var tooBig = new[] { new { name = "Enorme", parameters = Enumerable.Range(0, 23).Select(i => $"P{i}").ToArray() } };
        var refused = await service.Send(HttpMethod.Put, "/api/panels", window, new { panels = tooBig });
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);

        var restored = await Body(await service.Send(HttpMethod.Post, "/api/panels/restore", window));
        Assert.False(restored.GetProperty("custom").GetBoolean());
        Assert.Equal(3, restored.GetProperty("panels").GetArrayLength());
    }

    [Fact]
    public async Task Un_parametro_contrastado_queda_apuntado_para_su_variante()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        Task<HttpResponseMessage> Validate() =>
            service.Send(HttpMethod.Put, "/api/parameters/INMOT/validation", window, new { validated = true });

        // Se apunta a un coche, y del régimen hay que haber visto algo más que un cero.
        var anonymous = await Validate();
        Assert.Equal(HttpStatusCode.Conflict, anonymous.StatusCode);
        Assert.Contains("bastidor", await anonymous.Content.ReadAsStringAsync());
        service.Cable.Car.EngineRunning = false;
        await service.Scan(window);
        await Subscribe(service, window, "INMOT");
        await Sample(window, "INMOT");
        var stopped = await Validate();
        Assert.Equal(HttpStatusCode.Conflict, stopped.StatusCode);
        Assert.Contains("motor en marcha", await stopped.Content.ReadAsStringAsync());

        service.Cable.Car.EngineRunning = true;
        window.Forget();
        await window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("INMOT", out var rpm) && rpm.GetDouble() > 500,
            TimeSpan.FromSeconds(10));
        (await Validate()).EnsureSuccessStatusCode();
        var catalog = await service.Get("/api/parameters");
        var rpm = catalog.GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "INMOT");
        Assert.Equal(JsonValueKind.String, rpm.GetProperty("validatedAt").ValueKind);

        var unknown = await service.Send(HttpMethod.Put, "/api/parameters/NO_EXISTE/validation", window, new { validated = true });
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
