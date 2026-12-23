using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Worker;
using ObdCarScan.Tests.Support;
using Xunit.Abstractions;

namespace ObdCarScan.Tests.Service;

/// <summary>T-103 (trabajador), T-105 (registro de rechazos) y T-108 (registro y exportación).</summary>
public sealed class ScanServiceTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Escanear_devuelve_las_averias_y_se_guarda()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);

        var done = await service.Scan(window);
        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");

        AssertDemoFaults(scan);
        var modules = scan.GetProperty("modules").EnumerateArray().ToLookup(m => m.GetProperty("status").GetString());
        Assert.Equal(16, modules["ok"].Count());
        // El cambio automático no contesta: se le ha preguntado una vez y se dice que quizá el coche no lo lleva.
        Assert.Equal(0x18, Assert.Single(modules["not_installed"]).GetProperty("address").GetInt32());
        Assert.Single(service.Cable.Requests, r => r.Target == 0x18);
        var unknown = Module(scan, 0x92);
        Assert.Equal("ok", unknown.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, unknown.GetProperty("sgbd").ValueKind);
        Assert.Equal("d71n47c0", Module(scan, 0x12).GetProperty("sgbd").GetString());
        Assert.True(scan.GetProperty("odometerKm").GetInt32() > 0);
        var summary = (await service.Get("/api/scans"))[0];
        Assert.Equal(7, summary.GetProperty("faults").GetInt32());
    }

    [Fact]
    public async Task Cien_lecturas_seguidas_con_telemetria_dan_las_mismas_averias()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var subscribed = await service.Send(HttpMethod.Put, "/api/telemetry", window,
            new { parameters = new[] { "INMOT", "OBD_PID05_CEngDsT_tSens" } });
        subscribed.EnsureSuccessStatusCode();
        await window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("INMOT", out _), TimeSpan.FromSeconds(10));

        var clock = Stopwatch.StartNew();
        string[] withFaults = ["00", "12", "40", "72"];
        for (var i = 0; i < 100; i++)
        {
            // Uno de cada veinte, completo; los demás, los módulos que tienen averías.
            var done = await service.Scan(window, i % 20 == 0 ? null : new { modules = withFaults });
            Assert.True(done.GetProperty("complete").GetBoolean(), $"Lectura {i}: {done}");
            AssertDemoFaults(await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}"));
        }

        output.WriteLine($"100 lecturas en {clock.Elapsed.TotalSeconds:F1} s");
        // La telemetría sigue viva entre escaneos.
        window.Forget();
        await window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("INMOT", out _), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Al_irse_el_ultimo_cliente_cesa_el_trafico()
    {
        await using var service = await RunningService.Start();
        var window = await service.OpenWindow();
        await service.Connect(window);
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT" } }))
            .EnsureSuccessStatusCode();
        await window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("INMOT", out _), TimeSpan.FromSeconds(10));
        // Con respuestas lentas el escaneo dura varios segundos: así también se comprueba que se cancela.
        service.Cable.ResponseDelay = TimeSpan.FromMilliseconds(100);
        (await service.Send(HttpMethod.Post, "/api/scans", window)).EnsureSuccessStatusCode();
        await window.WaitFor("scan.progress", _ => true, TimeSpan.FromSeconds(10));

        await window.DisposeAsync();
        await Task.Delay(4000);
        service.Cable.ClearRequests();
        await Task.Delay(1500);

        Assert.Empty(service.Cable.Requests);
        var scans = await service.Get("/api/scans");
        Assert.False(scans[0].GetProperty("complete").GetBoolean());
        Assert.Equal("Escaneo cancelado.", scans[0].GetProperty("problem").GetString());
    }

    [Fact]
    public async Task Recargar_la_pagina_no_corta_el_escaneo()
    {
        await using var service = await RunningService.Start();
        var before = await service.OpenWindow();
        await service.Connect(before);
        service.Cable.ResponseDelay = TimeSpan.FromMilliseconds(60);
        (await service.Send(HttpMethod.Post, "/api/scans", before)).EnsureSuccessStatusCode();
        await before.WaitFor("scan.progress", _ => true, TimeSpan.FromSeconds(10));

        await before.DisposeAsync();
        await Task.Delay(1500);
        await using var after = await service.OpenWindow();

        var done = await after.WaitFor("scan.done", _ => true, TimeSpan.FromSeconds(60));
        Assert.True(done.GetProperty("complete").GetBoolean(), $"{done}");
    }

    [Fact]
    public async Task Una_ventana_que_deja_de_contestar_cuenta_como_ida()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT" } }))
            .EnsureSuccessStatusCode();
        await window.WaitFor("telemetry", _ => true, TimeSpan.FromSeconds(10));

        window.Mute = true;
        await Task.Delay(14_500);
        service.Cable.ClearRequests();
        await Task.Delay(1000);
        Assert.Empty(service.Cable.Requests);
    }

    [Fact]
    public async Task El_servicio_termina_en_menos_de_5_segundos()
    {
        var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT" } }))
            .EnsureSuccessStatusCode();
        (await service.Send(HttpMethod.Post, "/api/scans", window)).EnsureSuccessStatusCode();
        // Una centralita muda obliga a esperar al motor: el cierre no puede depender de ello.
        service.Cable.Behaviour = (_, _) => Misbehaviour.Silent;

        var clock = Stopwatch.StartNew();
        await service.DisposeAsync();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"Tardó {clock.Elapsed}");
    }

    [Fact]
    public async Task La_politica_rechaza_y_queda_registrado()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var session = service.Service<DiagnosisSession>();
        service.Cable.ClearRequests();

        await Assert.ThrowsAsync<PolicyViolationException>(() => service.Service<DiagnosisWorker>()
            .Run("prueba", JobPriority.Read, () => session.Bus!.Read(0x12, [0x31, 0x01, 0x0F])));

        Assert.DoesNotContain(service.Cable.Requests, r => r.Data is [0x31, ..]);
        var audit = await service.Get("/api/audit");
        Assert.Contains(audit.EnumerateArray(), e => e.GetProperty("kind").GetString() == "petición rechazada por la política"
            && e.GetProperty("detail").GetProperty("peticion").GetString() == "31010F");
    }

    [Fact]
    public async Task Lo_exportado_no_lleva_bastidor_y_el_registro_no_se_puede_alterar()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        var database = service.Service<Database>();

        // El bastidor está guardado (es el coche), pero no sale en lo exportado.
        var vehicle = service.Service<ScanStore>().CurrentVehicle();
        Assert.Equal(SimulatedCar.DemoVin, vehicle!.Vin);
        var export = await service.Http.GetStringAsync("/api/audit/export");
        var hex = Convert.ToHexString(Encoding.ASCII.GetBytes(SimulatedCar.DemoVin));
        Assert.DoesNotContain(SimulatedCar.DemoVin, export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SimulatedCar.DemoVin[^7..], export, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(hex[^14..], export, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("221010", export, StringComparison.Ordinal);
        Assert.Contains("621010" + string.Concat(Enumerable.Repeat("58", SimulatedCar.DemoVin.Length)), export,
            StringComparison.Ordinal);

        foreach (var sql in new[] { "DELETE FROM telegram", "UPDATE audit SET kind = 'x'" })
        {
            var error = Assert.Throws<SqliteException>(() => database.Write(c =>
            {
                using var command = c.CreateCommand();
                command.CommandText = sql;
                command.ExecuteNonQuery();
            }));
            Assert.Contains("solo inserción", error.Message, StringComparison.Ordinal);
        }
    }

    private static JsonElement Module(JsonElement scan, int address) =>
        scan.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("address").GetInt32() == address);

    private static void AssertDemoFaults(JsonElement scan)
    {
        var faults = scan.GetProperty("modules").EnumerateArray()
            .Where(m => m.GetProperty("faults").ValueKind == JsonValueKind.Array)
            .SelectMany(m => m.GetProperty("faults").EnumerateArray()
                .Select(f => m.GetProperty("address").GetInt32().ToString("X2", CultureInfo.InvariantCulture)
                             + ":" + f.GetProperty("codeHex").GetString()))
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(["00:A6D1", "12:480A", "12:4A5E", "12:4CE0", "40:D904", "72:9CB2", "72:9CCE"], faults);
    }
}
