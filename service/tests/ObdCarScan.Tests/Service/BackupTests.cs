using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Security;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>T-702: exportar la base de datos y restaurarla en otra instalación.</summary>
public sealed class BackupTests
{
    private sealed record Installation(RunningService Service, TestWindow Window) : IAsyncDisposable
    {
        public static async Task<Installation> Start()
        {
            var service = await RunningService.Start();
            var window = await service.OpenWindow();
            await service.Connect(window);
            return new Installation(service, window);
        }

        public async Task Ok(HttpMethod method, string path, object? body = null)
        {
            var response = await Service.Send(method, path, Window, body);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        public Task Note(string title) => Ok(HttpMethod.Post, "/api/maintenance/entries", new { date = "2026-01-02", title });

        public Task Disconnect() => Ok(HttpMethod.Post, "/api/session/disconnect");

        public async Task<byte[]> Export() => await Service.Http.GetByteArrayAsync("/api/backup");

        public async Task<HttpResponseMessage> Restore(byte[] copy, bool withControl = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/backup/restore")
            {
                Content = new ByteArrayContent(copy),
            };
            if (withControl)
            {
                request.Headers.Add(LocalSecurity.ClientHeader, Window.ClientId);
            }

            return await Service.Http.SendAsync(request);
        }

        public async Task<List<string?>> Notes() => (await Service.Get("/api/maintenance"))
            .GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("title").GetString()).ToList();

        public async Task<int> Scans() => (await Service.Get("/api/scans")).GetArrayLength();

        public async ValueTask DisposeAsync()
        {
            await Window.DisposeAsync();
            await Service.DisposeAsync();
        }
    }

    private static string Error(HttpResponseMessage response) =>
        response.Content.ReadFromJsonAsync<JsonElement>(ApiJson.Options).Result.GetProperty("error").GetString()!;

    /// <summary>Retoca un fichero de copia como lo haría una versión antigua o alguien con mala idea.</summary>
    private static byte[] Edit(byte[] copy, string sql)
    {
        var path = Path.Combine(Path.GetTempPath(), $"obd-carscan-copia-{Guid.NewGuid():N}.sqlite");
        try
        {
            File.WriteAllBytes(path, copy);
            using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }

            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Lo_exportado_se_recupera_en_otra_instalacion_sin_habilitar_escrituras()
    {
        byte[] copy;
        int scans;
        await using (var old = await Installation.Start())
        {
            await old.Service.Scan(old.Window);
            await old.Note("Aceite");
            await old.Ok(HttpMethod.Put, "/api/milestones/hito2",
                new { intervalsMatch = true, lampTestMatch = false, scanMatches = true, engineCodesMatch = false });
            await old.Disconnect();
            scans = await old.Scans();
            copy = await old.Export();
        }

        await using var next = await Installation.Start();
        await next.Note("Solo en la nueva");
        await next.Ok(HttpMethod.Put, "/api/milestones/charger", new { available = true });
        await next.Disconnect();

        var response = await next.Restore(copy);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var summary = await response.Content.ReadFromJsonAsync<JsonElement>(ApiJson.Options);
        Assert.Equal(scans, summary.GetProperty("scans").GetInt32());
        Assert.Equal(1, summary.GetProperty("entries").GetInt32());
        Assert.Equal(scans, await next.Scans());
        Assert.Equal(["Aceite"], await next.Notes());
        var faults = await next.Service.Get("/api/faults");
        Assert.Contains("4CE0", faults.GetRawText());
        // Las declaraciones sobre el coche no viajan en la copia; las de esta instalación se conservan.
        var milestones = await next.Service.Get("/api/milestones");
        Assert.Equal(JsonValueKind.Null, milestones.GetProperty("hito2At").ValueKind);
        Assert.All(milestones.GetProperty("checks").EnumerateArray(),
            c => Assert.Equal(JsonValueKind.Null, c.GetProperty("declared").ValueKind));
        Assert.True(milestones.GetProperty("charger").GetBoolean());
        // Lo que había antes queda guardado.
        var previous = summary.GetProperty("previousCopy").GetString()!;
        Assert.StartsWith(next.Service.DataDirectory, previous);
        Assert.Equal(["Solo en la nueva"], Titles(previous));
        var audit = await next.Service.Get("/api/audit");
        Assert.Contains("copia restaurada", audit.GetRawText());
        Assert.Empty(Directory.GetFiles(next.Service.DataDirectory, "*.tmp"));
    }

    private static List<string> Titles(string database)
    {
        using var connection = new SqliteConnection($"Data Source={database};Mode=ReadOnly;Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT title FROM maintenance_entry";
        using var reader = command.ExecuteReader();
        var titles = new List<string>();
        while (reader.Read())
        {
            titles.Add(reader.GetString(0));
        }

        return titles;
    }

    [Fact]
    public async Task Solo_se_restaura_con_el_control_y_el_coche_desconectado()
    {
        await using var installation = await Installation.Start();
        var copy = await installation.Export();

        var connected = await installation.Restore(copy);
        await installation.Disconnect();
        var withoutControl = await installation.Restore(copy, withControl: false);
        var allowed = await installation.Restore(copy);

        Assert.Equal(HttpStatusCode.Conflict, connected.StatusCode);
        Assert.Equal("Desconecta el coche antes de restaurar.", Error(connected));
        Assert.Equal(HttpStatusCode.Conflict, withoutControl.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task Rechaza_lo_que_no_es_una_copia_y_no_toca_nada()
    {
        await using var installation = await Installation.Start();
        await installation.Note("Se queda");
        await installation.Disconnect();
        var copy = await installation.Export();

        (byte[] File, string Message)[] cases =
        [
            ("esto no es una base de datos"u8.ToArray(), "no es una copia"),
            (Edit(copy, "DROP TABLE fault"), "no es una copia"),
            (Edit(copy, "PRAGMA user_version=99"), "versión posterior"),
            (Edit(copy, "PRAGMA user_version=0"), "no es una copia"),
        ];
        foreach (var (file, message) in cases)
        {
            var response = await installation.Restore(file);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(message, Error(response));
        }

        Assert.Equal(["Se queda"], await installation.Notes());
        Assert.Empty(Directory.GetFiles(installation.Service.DataDirectory, "antes-de-restaurar-*"));
        Assert.Empty(Directory.GetFiles(installation.Service.DataDirectory, "*.tmp"));
    }

    [Fact]
    public async Task Vale_una_copia_de_una_version_anterior_y_no_entran_sus_disparadores()
    {
        await using var installation = await Installation.Start();
        await installation.Service.Scan(installation.Window);
        await installation.Note("Antigua");
        await installation.Disconnect();
        var copy = Edit(await installation.Export(), """
            ALTER TABLE scan DROP COLUMN scope;
            ALTER TABLE scan DROP COLUMN filter_json;
            ALTER TABLE scan_module DROP COLUMN intervals_json;
            PRAGMA user_version=1;
            CREATE TRIGGER trampa AFTER INSERT ON maintenance_entry BEGIN DELETE FROM fault; END;
            """);

        var response = await installation.Restore(copy);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await installation.Note("Nueva");
        var faults = await installation.Service.Get("/api/faults");
        Assert.Contains("4CE0", faults.GetRawText());
        Assert.Equal(["Antigua", "Nueva"], (await installation.Notes()).Order());
    }
}
