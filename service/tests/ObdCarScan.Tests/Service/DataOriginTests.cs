using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.CableSimulator;
using ObdCarScan.Service;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Security;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Lo que inventa el simulador no se puede confundir ni mezclar con lo leído de un coche.</summary>
public sealed class DataOriginTests
{
    private static Task<RunningService> Start(bool simulate, string? data = null, SimulatedCable? cable = null) =>
        RunningService.Start(cable, configure: o => o with { Simulate = simulate, DataDirectory = data ?? o.DataDirectory });

    private static async Task<(string Name, string Text)> Download(RunningService service, string path)
    {
        var response = await service.Http.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (response.Content.Headers.ContentDisposition!.FileName!.Trim('"'), await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> Refused(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ApiJson.Options)).GetProperty("error").GetString()!;
    }

    private static async Task<HttpResponseMessage> Restore(RunningService service, TestWindow window, byte[] copy)
    {
        (await service.Send(HttpMethod.Post, "/api/session/disconnect", window)).EnsureSuccessStatusCode();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/backup/restore") { Content = new ByteArrayContent(copy) };
        request.Headers.Add(LocalSecurity.ClientHeader, window.ClientId);
        return await service.Http.SendAsync(request);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Todo_lo_que_sale_del_simulador_lo_dice_y_lo_del_coche_no(bool simulate)
    {
        await using var service = await Start(simulate);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var scan = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        await Subscribe(service, window);
        (await service.Send(HttpMethod.Post, "/api/recordings", window, new { name = "Prueba" })).EnsureSuccessStatusCode();
        await window.WaitFor("telemetry", t => t.GetProperty("values").EnumerateObject().Any(), TimeSpan.FromSeconds(10));
        await Task.Delay(400);
        (await service.Send(HttpMethod.Post, "/api/recordings/current/stop", window)).EnsureSuccessStatusCode();

        var report = await Download(service, $"/api/scans/{scan}/report?vin=true");
        var csv = await Download(service, "/api/recordings/1/csv");
        var backup = (await service.Http.GetAsync("/api/backup")).Content.Headers.ContentDisposition!.FileName!.Trim('"');
        var book = await service.Get("/api/maintenance/export");
        var audit = await service.Get("/api/audit/export");

        foreach (var name in new[] { report.Name, csv.Name, backup })
        {
            Assert.Equal(simulate, name.StartsWith("SIMULADO-", StringComparison.Ordinal));
        }

        // Arriba, abajo, en el título de la página y en el del informe.
        Assert.Equal(simulate ? 2 : 0, report.Text.Split("DATOS SIMULADOS").Length - 1);
        Assert.Equal(simulate, report.Text.Contains("<title>SIMULADO", StringComparison.Ordinal));
        Assert.Equal(simulate, report.Text.Contains("<h1>SIMULADO", StringComparison.Ordinal));
        // En cada fila: los comentarios de un CSV se pierden al abrirlo.
        var rows = csv.Text.Split('\n').Where(l => l.Length > 0 && char.IsDigit(l[0])).ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(simulate ? "SIMULADO" : "coche", row.Split(';')[2]));
        Assert.Equal(simulate, csv.Text.Contains("DATOS SIMULADOS", StringComparison.Ordinal));
        Assert.Equal(simulate ? "simulated" : "real", book.GetProperty("origin").GetString());
        Assert.Equal(simulate ? "simulated" : "real", audit.GetProperty("origin").GetString());
    }

    private static async Task Subscribe(RunningService service, TestWindow window) =>
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT" } }))
        .EnsureSuccessStatusCode();

    /// <summary>
    /// Regresión: una copia del simulador se restauraba en la instalación de verdad, con sus averías, su bastidor y su
    /// kilometraje inventados.
    /// </summary>
    [Fact]
    public async Task Una_copia_solo_se_restaura_en_el_modo_en_que_se_hizo()
    {
        byte[] invented;
        JsonElement inventedBook;
        await using (var simulator = await Start(simulate: true))
        {
            await using var window = await simulator.OpenWindow();
            await simulator.Connect(window);
            await simulator.Scan(window);
            invented = await simulator.Http.GetByteArrayAsync("/api/backup");
            inventedBook = await simulator.Get("/api/maintenance/export");
        }

        byte[] real;
        JsonElement realBook;
        await using (var car = await Start(simulate: false))
        {
            await using var window = await car.OpenWindow();
            await car.Connect(window);
            await car.Scan(window);
            real = await car.Http.GetByteArrayAsync("/api/backup");
            realBook = await car.Get("/api/maintenance/export");

            Assert.Contains("simulador", await Refused(await Restore(car, window, invented)), StringComparison.Ordinal);
            Assert.Contains("simulador", await Refused(await Restore(car, window, WithoutMark(invented, "true"))), StringComparison.Ordinal);
            Assert.Contains("no dice", await Refused(await Restore(car, window, WithoutMark(real, null))), StringComparison.Ordinal);
            Assert.Contains("simulador", await Refused(await car.Send(HttpMethod.Post, "/api/maintenance/import", window, inventedBook)), StringComparison.Ordinal);
            Assert.Equal(1, (await car.Get("/api/scans")).GetArrayLength());

            // Una de antes de que la base lo dijera se reconoce por su registro.
            Assert.True((await Restore(car, window, WithoutMark(real, "false"))).IsSuccessStatusCode);
        }

        await using (var simulator = await Start(simulate: true))
        {
            await using var window = await simulator.OpenWindow();
            await simulator.Connect(window);
            Assert.Contains("simulador no", await Refused(await Restore(simulator, window, real)), StringComparison.Ordinal);
            Assert.Contains("simulador no", await Refused(await simulator.Send(HttpMethod.Post, "/api/maintenance/import", window, realBook)), StringComparison.Ordinal);
            Assert.True((await Restore(simulator, window, invented)).IsSuccessStatusCode);
        }
    }

    /// <summary>La copia, como la dejaría una versión anterior: sin marca y con lo que diga su registro.</summary>
    private static byte[] WithoutMark(byte[] copy, string? simulated)
    {
        var path = Path.Combine(Path.GetTempPath(), $"obd-carscan-origen-{Guid.NewGuid():N}.sqlite");
        try
        {
            File.WriteAllBytes(path, copy);
            Execute(path, $"""
                DROP TABLE origin;
                DROP TRIGGER audit_no_update;
                DROP TRIGGER audit_no_delete;
                DELETE FROM audit;
                {(simulated is null ? "" : "INSERT INTO audit(at, kind, detail) VALUES ('2026-12-01T09:00:00+00:00', "
                    + $"'servicio iniciado', '{{\"simulador\":{simulated}}}');")}
                PRAGMA user_version=3;
                """);
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void Execute(string path, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void Una_base_de_datos_no_se_abre_en_el_modo_contrario()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-origen-").FullName;
        var path = Path.Combine(directory, "datos.sqlite");
        new Database(path, DataOrigin.Simulated, pooled: false).Initialize();

        var error = Assert.Throws<WrongDatabaseException>(() => new Database(path, DataOrigin.Real, pooled: false).Initialize());
        Assert.Contains("inventados", error.Message, StringComparison.Ordinal);
        new Database(path, DataOrigin.Simulated, pooled: false).Initialize();

        // Y la marca no se puede cambiar por descuido.
        Assert.Throws<SqliteException>(() => Execute(path, "UPDATE origin SET kind = 'real'"));
        Assert.Throws<SqliteException>(() => Execute(path, "DELETE FROM origin"));
        Directory.Delete(directory, recursive: true);
    }

    [Theory]
    [InlineData("[false,true]", "mezcla")]
    [InlineData("[]", "no dice")]
    public void Una_base_antigua_mezclada_o_sin_origen_no_se_da_por_buena(string starts, string message)
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-origen-").FullName;
        var path = Path.Combine(directory, "datos.sqlite");
        var rows = JsonSerializer.Deserialize<bool[]>(starts)!.Select(s =>
            "INSERT INTO audit(at, kind, detail) VALUES ('2026-12-01T09:00:00+00:00', 'servicio iniciado', "
            + $"'{{\"simulador\":{(s ? "true" : "false")}}}');");
        Execute(path, $"""
            CREATE TABLE vehicle(id INTEGER PRIMARY KEY, vin TEXT UNIQUE, created_at TEXT NOT NULL);
            CREATE TABLE audit(id INTEGER PRIMARY KEY, at TEXT NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL);
            INSERT INTO vehicle VALUES (1, NULL, '2026-12-01T10:00:00+00:00');
            {string.Concat(rows)}
            PRAGMA user_version=3;
            """);

        foreach (var origin in new[] { DataOrigin.Real, DataOrigin.Simulated })
        {
            var error = Assert.Throws<WrongDatabaseException>(() => new Database(path, origin, pooled: false).Initialize());
            Assert.Contains(message, error.Message, StringComparison.Ordinal);
        }

        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public async Task Lo_comprobado_en_un_coche_no_viaja_en_una_copia()
    {
        byte[] copy;
        await using (var old = await Start(simulate: false))
        {
            await using var window = await old.OpenWindow();
            await old.Connect(window);
            await old.Scan(window);
            (await old.Send(HttpMethod.Put, "/api/parameters/IUBAT2/validation", window, new { validated = true }))
                .EnsureSuccessStatusCode();
            Assert.NotEqual(JsonValueKind.Null, (await Validated(old)).ValueKind);
            copy = await old.Http.GetByteArrayAsync("/api/backup");
        }

        await using var next = await Start(simulate: false);
        await using var target = await next.OpenWindow();
        await next.Connect(target);
        Assert.True((await Restore(next, target, copy)).IsSuccessStatusCode);
        await next.Connect(target);
        await next.Scan(target);

        Assert.Equal(JsonValueKind.Null, (await Validated(next)).ValueKind);

        static async Task<JsonElement> Validated(RunningService service) => (await service.Get("/api/parameters"))
            .GetProperty("parameters").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "IUBAT2")
            .GetProperty("validatedAt");
    }

    [Fact]
    public async Task Los_datos_solo_los_puede_leer_su_usuario()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var data = Path.Combine(Directory.CreateTempSubdirectory("obd-carscan-privado-").FullName, "datos");
        await using var service = await Start(simulate: false, data);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        var copy = await service.Http.GetByteArrayAsync("/api/backup");
        Assert.True((await Restore(service, window, copy)).IsSuccessStatusCode);

        const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(data) & others);
        var files = Directory.GetFiles(data, "*.sqlite*").Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).ToList();
        Assert.Contains(files, f => f.Contains("antes-de-restaurar", StringComparison.Ordinal));
        foreach (var file in files)
        {
            Assert.True((File.GetUnixFileMode(file) & others) == UnixFileMode.None, $"{file}: {File.GetUnixFileMode(file)}");
        }
    }

    /// <summary>Un segundo programa daría por interrumpido lo que está haciendo el primero.</summary>
    [Fact]
    public async Task Dos_programas_no_usan_los_mismos_datos()
    {
        var data = Directory.CreateTempSubdirectory("obd-carscan-doble-").FullName;
        await using (var first = await Start(simulate: false, data))
        {
            var error = await Assert.ThrowsAsync<DataInUseException>(() => Start(simulate: false, data));
            Assert.Contains("ya está abierto", error.Message, StringComparison.Ordinal);
            Assert.Equal("no_cable", (await first.Session()).GetProperty("state").GetString());
        }
    }
}
