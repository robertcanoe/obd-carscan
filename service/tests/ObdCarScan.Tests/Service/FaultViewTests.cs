using System.Globalization;
using System.Net;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Service.Settings;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Faults;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Fase 2 a través de la API: inventario, averías, reintentos, comparación e informe.</summary>
public sealed class FaultViewTests
{
    [Fact]
    public async Task Antes_de_escanear_los_modulos_de_serie_estan_sin_leer_y_los_opcionales_no_aparecen()
    {
        await using var service = await RunningService.Start();

        var inventory = await service.Get("/api/modules");

        Assert.Equal(JsonValueKind.Null, inventory.GetProperty("lastScan").ValueKind);
        var modules = inventory.GetProperty("modules").EnumerateArray().ToList();
        Assert.Equal([0x00, 0x01, 0x12, 0x29, 0x40, 0x60, 0x72], modules.Select(m => m.GetProperty("address").GetInt32()));
        Assert.All(modules, m => Assert.Equal("not_scanned", m.GetProperty("state").GetString()));
        Assert.Empty((await service.Get("/api/faults")).EnumerateArray());
        Assert.Equal("not_scanned",
            (await service.Get("/api/modules/72")).GetProperty("summary").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await service.Send(HttpMethod.Get, "/api/modules/64", null)).StatusCode);
    }

    [Fact]
    public async Task Tras_escanear_el_inventario_y_las_averias_dicen_lo_que_hay()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);

        var inventory = await service.Get("/api/modules");
        Assert.Equal(7, inventory.GetProperty("lastScan").GetProperty("faults").GetInt32());
        var engine = Module(inventory, 0x12);
        Assert.Equal("faults", engine.GetProperty("state").GetString());
        Assert.Equal(3, engine.GetProperty("faultCount").GetInt32());
        Assert.Equal(2, engine.GetProperty("presentCount").GetInt32());
        Assert.Equal("high", engine.GetProperty("worstSeverity").GetString());
        Assert.Equal("9999003", engine.GetProperty("partNumber").GetString());
        Assert.Equal("2009-03-12", engine.GetProperty("productionDate").GetString());
        var unknown = Module(inventory, 0x92);
        Assert.False(unknown.GetProperty("identified").GetBoolean());
        Assert.Equal("no_faults", Module(inventory, 0x60).GetProperty("state").GetString());

        var faults = (await service.Get("/api/faults")).EnumerateArray().ToList();
        Assert.Equal(7, faults.Count);
        Assert.Equal("4CE0", faults[0].GetProperty("fault").GetProperty("codeHex").GetString());
        Assert.Equal("DDE", faults[0].GetProperty("moduleName").GetString());
        var history = Assert.Single(faults[0].GetProperty("fault").GetProperty("history").EnumerateArray());
        Assert.True(history.GetProperty("read").GetBoolean());

        var detail = await service.Get("/api/modules/40");
        Assert.Equal("Prueba: entrada informativa",
            detail.GetProperty("info")[0].GetProperty("text").GetProperty("original").GetString());
        Assert.Equal(4, (await service.Get("/api/rules/severity")).GetArrayLength());
    }

    [Theory]
    [InlineData(Misbehaviour.None, "faults")]
    [InlineData(Misbehaviour.Pending, "faults")]
    [InlineData(Misbehaviour.ConditionsNotCorrect, "unreadable")]
    [InlineData(Misbehaviour.ServiceNotSupported, "unreadable")]
    [InlineData(Misbehaviour.Silent, "unreadable")]
    [InlineData(Misbehaviour.BadChecksum, "unreadable")]
    [InlineData(Misbehaviour.Truncated, "unreadable")]
    public async Task Ningun_fallo_al_leer_un_modulo_acaba_en_sin_averias(Misbehaviour behaviour, string state)
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        service.Cable.Behaviour = (address, data) =>
            address == 0x72 && data[0] == 0x18 ? behaviour : Misbehaviour.None;

        var done = await service.Scan(window);

        // El fallo de un módulo no detiene el escaneo de los demás.
        Assert.True(done.GetProperty("complete").GetBoolean(), done.ToString());
        var inventory = await service.Get("/api/modules");
        Assert.Equal(state, Module(inventory, 0x72).GetProperty("state").GetString());
        Assert.Equal(3, Module(inventory, 0x12).GetProperty("faultCount").GetInt32());
        var faults = (await service.Get("/api/faults")).EnumerateArray()
            .Count(f => f.GetProperty("address").GetInt32() == 0x72);
        Assert.Equal(state == "faults" ? 2 : 0, faults);
    }

    [Fact]
    public async Task Desenchufar_el_cable_a_media_lectura_no_acaba_en_sin_averias()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        service.Cable.Behaviour = (address, data) =>
        {
            if (address == 0x72 && data[0] == 0x18)
            {
                service.Cable.Unplugged = true;
            }

            return Misbehaviour.None;
        };

        var done = await service.Scan(window);

        Assert.False(done.GetProperty("complete").GetBoolean());
        var frm = Module(await service.Get("/api/modules"), 0x72);
        Assert.Equal("unreadable", frm.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Reintentar_un_modulo_y_comparar_los_escaneos()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        service.Cable.Behaviour = (address, _) => address == 0x72 ? Misbehaviour.Silent : Misbehaviour.None;
        var first = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        Assert.Equal("no_response", Module(await service.Get("/api/modules"), 0x72).GetProperty("state").GetString());

        service.Cable.Behaviour = null;
        window.Forget();
        var response = await service.Send(HttpMethod.Post, "/api/scans", window, new { modules = new[] { "72" } });
        response.EnsureSuccessStatusCode();
        var done = await window.WaitFor("scan.done", _ => true, TimeSpan.FromSeconds(30));
        var retry = done.GetProperty("scanId").GetInt64();

        var scan = await service.Get($"/api/scans/{retry}");
        Assert.Equal([0x72], scan.GetProperty("scope").EnumerateArray().Select(a => a.GetInt32()));
        Assert.Single(scan.GetProperty("modules").EnumerateArray());
        var inventory = await service.Get("/api/modules");
        Assert.Equal("faults", Module(inventory, 0x72).GetProperty("state").GetString());
        // El último escaneo completo sigue siendo el primero.
        Assert.Equal(first, inventory.GetProperty("lastScan").GetProperty("id").GetInt64());

        var diff = await service.Get($"/api/scans/{first}/diff/{retry}");
        var frm = Assert.Single(diff.GetProperty("modules").EnumerateArray());
        Assert.False(frm.GetProperty("comparable").GetBoolean());
        Assert.Equal("No contestó en el escaneo anterior.", frm.GetProperty("reason").GetString());

        // Un escaneo completo después de borrar una avería: desaparece y las demás persisten.
        service.Cable.Car.Ecu(0x12).Faults.RemoveAll(f => f.Code == 0x4A5E);
        window.Forget();
        var third = (await service.Scan(window)).GetProperty("scanId").GetInt64();
        var engine = (await service.Get($"/api/scans/{first}/diff/{third}")).GetProperty("modules").EnumerateArray()
            .Single(m => m.GetProperty("address").GetInt32() == 0x12);
        Assert.Equal("4A5E", Assert.Single(engine.GetProperty("gone").EnumerateArray()).GetProperty("codeHex").GetString());
        Assert.Equal(2, engine.GetProperty("persistent").GetArrayLength());
    }

    [Fact]
    public async Task El_informe_no_lleva_el_bastidor_salvo_que_se_pida()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var id = (await service.Scan(window)).GetProperty("scanId").GetInt64();

        var response = await service.Send(HttpMethod.Get, $"/api/scans/{id}/report", null);
        response.EnsureSuccessStatusCode();
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        var report = await response.Content.ReadAsStringAsync();
        Assert.Contains("Informe de diagnóstico", report, StringComparison.Ordinal);
        Assert.Contains("4CE0", report, StringComparison.Ordinal);
        Assert.DoesNotContain(SimulatedCar.DemoVin, report, StringComparison.Ordinal);
        // La fecha va en español aunque el programa funcione sin ICU.
        Assert.Matches(@"Escaneo del \d{1,2} de [a-z]+ de \d{4}, \d{2}:\d{2}", report);

        var asked = await (await service.Send(HttpMethod.Get, $"/api/scans/{id}/report?vin=true", null))
            .Content.ReadAsStringAsync();
        Assert.Contains(SimulatedCar.DemoVin, asked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task El_codigo_P_de_la_DDE_aparece_solo_tras_el_hito_2()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        service.Cable.Car.Ecu(0x12).Faults.Single(f => f.Code == 0x4CE0).Detail = FaultInterpreterTests.FilterDetail;
        await service.Scan(window);

        var before = (await service.Get("/api/faults"))[0].GetProperty("fault");
        Assert.True(before.GetProperty("withheld").GetBoolean());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("pCode").ValueKind);

        (await service.Send(HttpMethod.Put, "/api/milestones/hito2", window,
            new { intervalsMatch = false, lampTestMatch = false, scanMatches = false, engineCodesMatch = true }))
            .EnsureSuccessStatusCode();
        var after = (await service.Get("/api/faults"))[0].GetProperty("fault");
        Assert.Equal("P2002", after.GetProperty("pCode").GetProperty("code").GetString());

        // En otro coche no se ha contrastado nada.
        service.Cable.Car.Ecu(0x40).Vin = "VINDEPRUEBA00000B";
        window.Forget();
        await service.Scan(window);
        var other = (await service.Get("/api/faults"))[0].GetProperty("fault");
        Assert.True(other.GetProperty("withheld").GetBoolean());
    }

    private static JsonElement Module(JsonElement inventory, int address) =>
        inventory.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("address").GetInt32() == address);
}
