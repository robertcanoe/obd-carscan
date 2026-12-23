using System.Net;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Lo que se puede sacar de la aplicación: comparación, averías en CSV, libro y notas. Ninguno lleva el bastidor.</summary>
public sealed class ReportTests
{
    private static async Task<(RunningService, TestWindow)> Start()
    {
        var service = await RunningService.Start();
        var window = await service.OpenWindow();
        await service.Connect(window);
        return (service, window);
    }

    private static async Task<(string Name, string Text)> Download(RunningService service, string path)
    {
        using var response = await service.Http.GetAsync(path);
        response.EnsureSuccessStatusCode();
        return (response.Content.Headers.ContentDisposition!.FileNameStar!, WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync()));
    }

    private static void NoVin(RunningService service, string text)
    {
        var vin = service.Service<ScanStore>().Vins().Single();
        Assert.DoesNotContain(vin, text, StringComparison.Ordinal);
        Assert.DoesNotContain(vin[^7..], text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task La_comparacion_se_descarga_con_lo_nuevo_lo_que_ya_no_esta_y_las_notas()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        var first = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        Assert.Equal(HttpStatusCode.NoContent,
            (await service.Send(HttpMethod.Put, $"/api/scans/{first}/note", window, new { note = "  antes de cambiar la <EGR>  " })).StatusCode);
        // La DDE pierde una avería y gana otra; el DSC deja de contestar.
        var engine = service.Cable.Car.Ecu(0x12);
        var gone = engine.Faults[0];
        engine.Faults.RemoveAt(0);
        engine.Faults.Add(new SimulatedFault(0x4D00, 0x24) { MileageKm = 187_000 });
        service.Cable.Behaviour = (address, _) => address == 0x29 ? Misbehaviour.Silent : Misbehaviour.None;
        var second = (await service.Scan(window)).GetProperty("scanId").GetInt64();

        var (name, html) = await Download(service, $"/api/scans/{first}/diff/{second}/report");

        Assert.StartsWith("comparacion-e90-", name, StringComparison.Ordinal);
        Assert.Contains("<td>Nueva</td><td>4D00</td>", html, StringComparison.Ordinal);
        Assert.Contains($"<td>Ya no está</td><td>{gone.Code:X4}</td>", html, StringComparison.Ordinal);
        Assert.Contains("No comparable: No contestó en el escaneo posterior.", html, StringComparison.Ordinal);
        Assert.Contains("antes de cambiar la <EGR>", html, StringComparison.Ordinal);
        NoVin(service, html);
        // Lo que escribe el usuario no se cuela como código en el informe.
        var raw = await service.Http.GetStringAsync($"/api/scans/{first}/diff/{second}/report");
        Assert.DoesNotContain("<EGR>", raw, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await service.Http.GetAsync($"/api/scans/{first}/diff/999/report")).StatusCode);
    }

    [Fact]
    public async Task Las_averias_en_CSV_dicen_tambien_lo_que_no_se_leyo()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        service.Cable.Behaviour = (address, _) => address == 0x29 ? Misbehaviour.Silent : Misbehaviour.None;
        var id = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        await service.Send(HttpMethod.Put, $"/api/scans/{id}/note", window, new { note = "línea una\nlínea dos" });

        var (name, csv) = await Download(service, $"/api/scans/{id}/csv");

        Assert.StartsWith("averias-e90-", name, StringComparison.Ordinal);
        var lines = csv.TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("# Nota: línea una línea dos", lines);
        Assert.Contains("# Incompleto. Sin leer: DSC", lines);
        var header = lines.Single(l => l.StartsWith("origen;", StringComparison.Ordinal)).Split(';');
        var rows = lines.Where(l => l.StartsWith("coche;", StringComparison.Ordinal)).ToList();
        var faults = (await service.Get($"/api/scans/{id}")).GetProperty("modules").EnumerateArray()
            .Where(m => m.GetProperty("faults").ValueKind == JsonValueKind.Array).Sum(m => m.GetProperty("faults").GetArrayLength());
        Assert.Equal(faults, rows.Count);
        Assert.Contains(rows, r => r.StartsWith("coche;DDE;12;d71n47c0;4CE0;", StringComparison.OrdinalIgnoreCase));
        Assert.All(rows, r => Assert.True(r.Split(';').Length >= header.Length));
        NoVin(service, csv);
    }

    [Fact]
    public async Task La_nota_de_un_escaneo_se_guarda_se_ve_en_la_lista_y_se_quita()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        await using var watching = await service.OpenWindow();
        var id = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        async Task<string?> Note() => (await service.Get("/api/scans"))[0].GetProperty("note").GetString();

        Assert.Null(await Note());
        Assert.Equal(HttpStatusCode.NoContent, (await service.Send(HttpMethod.Put, $"/api/scans/{id}/note", window, new { note = "tras la ITV" })).StatusCode);
        Assert.Equal("tras la ITV", await Note());
        Assert.Contains("tras la ITV", (await Download(service, $"/api/scans/{id}/report")).Text, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await service.Send(HttpMethod.Put, $"/api/scans/{id}/note", window, new { note = new string('x', 301) })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await service.Send(HttpMethod.Put, $"/api/scans/{id}/note", watching, new { note = "no" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await service.Send(HttpMethod.Put, "/api/scans/999/note", window, new { note = "no" })).StatusCode);
        Assert.Equal("tras la ITV", await Note());

        Assert.Equal(HttpStatusCode.NoContent, (await service.Send(HttpMethod.Put, $"/api/scans/{id}/note", window, new { note = "  " })).StatusCode);
        Assert.Null(await Note());
    }

    [Fact]
    public async Task El_libro_se_imprime_con_el_gasto_y_lo_pendiente()
    {
        await using var service = await RunningService.Start(configure: o => o with { Simulate = true });
        await using var window = await service.OpenWindow();
        async Task Post(string path, object body) => (await service.Send(HttpMethod.Post, path, window, body)).EnsureSuccessStatusCode();
        await Post("/api/maintenance/entries", new { date = "2026-03-01", km = 180_000, title = "Aceite y filtro", parts = "5W-30", cost = 89.9, notes = (string?)null });
        await Post("/api/maintenance/entries", new { date = "2026-05-02", km = 184_000, title = "Pastillas", cost = 60.1 });
        await Post("/api/maintenance/reminders", new { title = "Correa auxiliar", dueKm = 190_000 });

        var (name, html) = await Download(service, "/api/maintenance/report");

        Assert.StartsWith("SIMULADO-libro-e90-", name, StringComparison.Ordinal);
        Assert.Contains("150,00 €", html, StringComparison.Ordinal);
        Assert.True(html.IndexOf("Pastillas", StringComparison.Ordinal) < html.IndexOf("Aceite y filtro", StringComparison.Ordinal));
        Assert.Contains("Correa auxiliar", html, StringComparison.Ordinal);
        Assert.Contains(DataOrigins.Notice, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Se_sabe_cuando_fue_la_ultima_copia_y_que_no_esta_en_ella()
    {
        var (service, window) = await Start();
        await using var _ = service;
        await using var __ = window;
        async Task<JsonElement> Status() => await service.Get("/api/backup/status");
        await service.Scan(window);
        var never = await Status();
        Assert.Equal(JsonValueKind.Null, never.GetProperty("lastCopyAt").ValueKind);
        Assert.Equal(1, never.GetProperty("scansSince").GetInt32());
        Assert.Equal(service.DataDirectory, never.GetProperty("folder").GetString());
        Assert.Empty(never.GetProperty("automatic").EnumerateArray());

        var copy = await service.Http.GetByteArrayAsync("/api/backup");
        Assert.Equal(0, (await Status()).GetProperty("scansSince").GetInt32());
        await service.Scan(window);
        (await service.Send(HttpMethod.Post, "/api/maintenance/entries", window, new { date = "2026-05-02", title = "Pastillas" })).EnsureSuccessStatusCode();
        var later = await Status();
        Assert.Equal(1, later.GetProperty("scansSince").GetInt32());
        Assert.Equal(1, later.GetProperty("entriesSince").GetInt32());

        (await service.Send(HttpMethod.Post, "/api/session/disconnect", window)).EnsureSuccessStatusCode();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/backup/restore") { Content = new ByteArrayContent(copy) };
        request.Headers.Add("X-Client-Id", window.ClientId);
        (await service.Http.SendAsync(request)).EnsureSuccessStatusCode();
        var restored = await Status();
        Assert.Equal(0, restored.GetProperty("scansSince").GetInt32());
        var automatic = Assert.Single(restored.GetProperty("automatic").EnumerateArray());
        Assert.StartsWith("antes-de-restaurar-", automatic.GetProperty("name").GetString(), StringComparison.Ordinal);
        Assert.True(automatic.GetProperty("bytes").GetInt64() > 0);
    }
}
