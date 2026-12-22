using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Fase 4: ficha del vehículo, intervalos de servicio, filtro y libro de mantenimiento.</summary>
public sealed class VehicleTests
{
    private static string Day(int offset) => DateTime.Now.AddDays(offset).ToString("yyyy-MM-dd");

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<string> Error(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
    }

    private static List<JsonElement> Items(JsonElement element, string property) =>
        [.. element.GetProperty(property).EnumerateArray()];

    [Fact]
    public async Task Sin_escanear_no_se_inventa_nada()
    {
        await using var service = await RunningService.Start();

        var card = await service.Get("/api/vehicle");
        Assert.Equal(JsonValueKind.Null, card.GetProperty("vinMasked").ValueKind);
        Assert.Equal(JsonValueKind.Null, card.GetProperty("odometerKm").ValueKind);
        var intervals = await service.Get("/api/service");
        Assert.Empty(Items(intervals, "items"));
        Assert.All(Items(intervals, "sources"),
            s => Assert.Contains("escanea", s.GetProperty("problem").GetString()));
        var filter = await service.Get("/api/filter");
        Assert.Equal(JsonValueKind.Null, filter.GetProperty("readAt").ValueKind);
        Assert.Empty(Items(filter, "values"));
    }

    [Fact]
    public async Task Tras_un_escaneo_hay_ficha_intervalos_y_filtro()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);

        var card = await service.Get("/api/vehicle");
        var masked = card.GetProperty("vinMasked").GetString()!;
        Assert.NotEqual(SimulatedCar.DemoVin, masked);
        Assert.DoesNotContain(SimulatedCar.DemoVin[..10], masked);
        Assert.Equal(187_654, card.GetProperty("odometerKm").GetInt32());
        Assert.Equal("d71n47c0", card.GetProperty("engineSgbd").GetString());
        var vin = await service.Get("/api/vehicle/vin");
        Assert.Equal(SimulatedCar.DemoVin, vin.GetProperty("vin").GetString());

        var intervals = await service.Get("/api/service");
        var items = Items(intervals, "items");
        Assert.Equal(7, items.Count);
        Assert.All(Items(intervals, "sources"), s => Assert.Equal(JsonValueKind.Null, s.GetProperty("problem").ValueKind));
        Assert.Equal(
            items.Select(i => i.GetProperty("percentAvailable").GetInt32()).Order(),
            items.Select(i => i.GetProperty("percentAvailable").GetInt32()));
        var oil = items.Single(i => i.GetProperty("address").GetInt32() == 0x12 && i.GetProperty("kind").GetInt32() == 1);
        Assert.Equal("Aceite de motor", oil.GetProperty("label").GetString());
        Assert.Equal(12_000, oil.GetProperty("remaining").GetInt32());
        Assert.Equal("distance", oil.GetProperty("unit").GetString());
        var brakeFluid = items.Single(i => i.GetProperty("address").GetInt32() == 0x60 && i.GetProperty("kind").GetInt32() == 3);
        Assert.Equal("time", brakeFluid.GetProperty("unit").GetString());
        Assert.Equal(210, brakeFluid.GetProperty("remaining").GetInt32());
        Assert.Equal(2027, brakeFluid.GetProperty("dueYear").GetInt32());

        var filter = await service.Get("/api/filter");
        Assert.Equal("d71n47c0", filter.GetProperty("sgbd").GetString());
        var values = Items(filter, "values").ToDictionary(v => v.GetProperty("name").GetString()!);
        Assert.Equal(12.5, values["IMRUP"].GetProperty("value").GetDouble(), 1);
        Assert.Equal(("km", 170.747), Value(values["IDSLRE"]));
        Assert.Equal(("h", 4.25), Value(values["PFltRgn_tiSnceRgn"]));
        Assert.Equal(("km", 89_760.0), Value(values["PCBS_lDistanceOut"]));
        Assert.Equal(214, values["PFltRgn_ctRgnSucEEP_mp"].GetProperty("value").GetDouble());
        Assert.All(values.Values, v => Assert.False(v.GetProperty("validated").GetBoolean()));
        Assert.Equal([187_483, 187_110, 186_740, 186_370, 185_990],
            Items(filter, "lastRegenerationsKm").Select(k => k.GetInt32()));
        Assert.Equal(0, filter.GetProperty("request").GetInt32());
        Assert.Equal("0x00000000", filter.GetProperty("statusRegister").GetString());
        Assert.Equal(JsonValueKind.Null, filter.GetProperty("missing").ValueKind);

        static (string?, double) Value(JsonElement v) =>
            (v.GetProperty("unit").GetString(), v.GetProperty("value").GetDouble());
    }

    /// <summary>Regresión: con unas tablas provisionales se pedía escanear otra vez, que no habría servido de nada.</summary>
    [Fact]
    public async Task Si_la_DDE_no_permite_leer_valores_se_dice_en_vez_de_pedir_otro_escaneo()
    {
        await using var service = await RunningService.Start(
            new SimulatedCable(DemoProfile.CarWithEngine("d71n47a0", 0x0011)));
        await using var window = await service.OpenWindow();
        Assert.Equal("Sin datos: escanea el coche.", (await service.Get("/api/filter")).GetProperty("missing").GetString());
        await service.Connect(window);
        await service.Scan(window, new { stoppedConfirmed = true });

        var filter = await service.Get("/api/filter");

        Assert.Equal(JsonValueKind.Null, filter.GetProperty("readAt").ValueKind);
        Assert.Contains("d71n47a0", filter.GetProperty("missing").GetString(), StringComparison.Ordinal);
        Assert.Contains("provisionales", filter.GetProperty("missing").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cada_fuente_que_falta_dice_por_que()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x29).ServiceIntervals = null;
        await using var service = await RunningService.Start(
            new SimulatedCable(new SimulatedCar(car.Ecus.Where(e => e.Address != 0x78))));
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);

        var intervals = await service.Get("/api/service");
        var problems = Items(intervals, "sources").ToDictionary(
            s => s.GetProperty("address").GetInt32(), s => s.GetProperty("problem").GetString());
        Assert.Null(problems[0x12]);
        Assert.False(string.IsNullOrEmpty(problems[0x29]));
        Assert.DoesNotContain("escanea", problems[0x29]);
        Assert.Contains("contest", problems[0x78]);
        Assert.DoesNotContain(Items(intervals, "items"), i => i.GetProperty("address").GetInt32() is 0x29 or 0x78);
    }

    [Fact]
    public async Task El_libro_guarda_valida_y_avisa_de_lo_que_vence()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);

        Task<HttpResponseMessage> Post(string path, object body) => service.Send(HttpMethod.Post, path, window, body);

        Assert.Contains("título", await Error(await Post("/api/maintenance/entries", new { date = Day(0), title = " " })));
        Assert.Contains("kilometraje",
            await Error(await Post("/api/maintenance/entries", new { date = Day(0), title = "Aceite", km = -1 })));
        Assert.Contains("vence", await Error(await Post("/api/maintenance/reminders", new { title = "Sin fecha" })));

        var entry = await Body(await Post("/api/maintenance/entries", new
        {
            date = "2026-11-02", km = 180_000, title = "Cambio de aceite", parts = "Filtro y 5 l", cost = 89.5,
            notes = "Inventado", serviceKind = 1,
        }));
        var id = entry.GetProperty("id").GetInt64();
        (await service.Send(HttpMethod.Put, $"/api/maintenance/entries/{id}", window,
            new { date = "2026-11-03", km = 180_010, title = "Cambio de aceite y filtro", cost = 90 }))
            .EnsureSuccessStatusCode();

        // Recordatorios: vencido, pronto y en orden, con el kilometraje del escaneo (187 654).
        await Body(await Post("/api/maintenance/reminders", new { title = "Vencido por km", dueKm = 187_000 }));
        await Body(await Post("/api/maintenance/reminders", new { title = "Pronto por fecha", dueDate = Day(10) }));
        var repeating = await Body(await Post("/api/maintenance/reminders",
            new { title = "Líquido de frenos", dueDate = Day(400), intervalMonths = 24, intervalKm = 60_000, dueKm = 240_000 }));

        var book = await service.Get("/api/maintenance");
        Assert.Equal(187_654, book.GetProperty("odometerKm").GetInt32());
        var states = Items(book, "reminders").ToDictionary(
            r => r.GetProperty("reminder").GetProperty("title").GetString()!, r => r.GetProperty("state").GetString());
        Assert.Equal("overdue", states["Vencido por km"]);
        Assert.Equal("soon", states["Pronto por fecha"]);
        Assert.Equal("ok", states["Líquido de frenos"]);
        var written = Assert.Single(Items(book, "entries"));
        Assert.Equal("Cambio de aceite y filtro", written.GetProperty("title").GetString());
        Assert.Equal(90, written.GetProperty("cost").GetDouble());
        Assert.Equal(JsonValueKind.Null, written.GetProperty("parts").ValueKind);

        // Hecho: el siguiente se programa desde la fecha y el kilometraje, y queda en el libro.
        var repeatingId = repeating.GetProperty("id").GetInt64();
        var done = $"/api/maintenance/reminders/{repeatingId}/done";
        Assert.Contains("kilometraje", await Error(await Post(done, new { date = Day(0), addEntry = false })));
        (await Post(done, new { date = "2026-12-22", km = 188_000, addEntry = true })).EnsureSuccessStatusCode();
        Assert.Contains("hecho", await Error(await Post(done, new { date = Day(0), km = 188_000, addEntry = false })));

        book = await service.Get("/api/maintenance");
        var next = Items(book, "reminders").Select(r => r.GetProperty("reminder"))
            .Single(r => r.GetProperty("title").GetString() == "Líquido de frenos"
                && r.GetProperty("doneAt").ValueKind == JsonValueKind.Null);
        Assert.Equal(248_000, next.GetProperty("dueKm").GetInt32());
        Assert.Equal("2028-12-22", next.GetProperty("dueDate").GetString());
        Assert.Equal(2, Items(book, "entries").Count);

        Assert.Equal(HttpStatusCode.NoContent,
            (await service.Send(HttpMethod.Delete, $"/api/maintenance/entries/{id}", window)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await service.Send(HttpMethod.Delete, $"/api/maintenance/entries/{id}", window)).StatusCode);

        var audit = await service.Get("/api/audit");
        Assert.Contains(audit.EnumerateArray(), a => a.GetProperty("kind").GetString() == "libro: entrada añadida");
    }

    [Fact]
    public async Task La_copia_del_libro_se_importa_en_otra_base_sin_duplicar()
    {
        JsonElement export;
        await using (var source = await RunningService.Start())
        {
            await using var window = await source.OpenWindow();
            // Sin escanear: el libro también vale para anotar trabajos antiguos.
            await Body(await source.Send(HttpMethod.Post, "/api/maintenance/entries", window,
                new { date = "2025-05-01", km = 150_000, title = "Pastillas", cost = 120 }));
            await Body(await source.Send(HttpMethod.Post, "/api/maintenance/reminders", window,
                new { title = "ITV", dueDate = "2027-03-01", intervalMonths = 12 }));
            export = await source.Get("/api/maintenance/export");
        }

        await using var service = await RunningService.Start();
        await using var target = await service.OpenWindow();
        var first = await Body(await service.Send(HttpMethod.Post, "/api/maintenance/import", target, export));
        Assert.Equal((1, 1, 0), Counts(first));
        var second = await Body(await service.Send(HttpMethod.Post, "/api/maintenance/import", target, export));
        Assert.Equal((0, 0, 2), Counts(second));
        var book = await service.Get("/api/maintenance");
        Assert.Equal("Pastillas", Assert.Single(Items(book, "entries")).GetProperty("title").GetString());
        Assert.Equal(150_000, book.GetProperty("odometerKm").GetInt32());

        Assert.Contains("versión", await Error(await service.Send(HttpMethod.Post, "/api/maintenance/import", target,
            new { version = 99, exportedAt = DateTimeOffset.Now, entries = Array.Empty<object>(), reminders = Array.Empty<object>() })));
        Assert.Contains("copia", await Error(await service.Send(HttpMethod.Post, "/api/maintenance/import", target,
            new { version = 2 })));

        static (int, int, int) Counts(JsonElement r) =>
            (r.GetProperty("entries").GetInt32(), r.GetProperty("reminders").GetInt32(), r.GetProperty("skipped").GetInt32());
    }
}
