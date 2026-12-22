using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Service;
using ObdCarScan.Service.Api;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>T-501 (preparar y ejecutar) y T-502 (borrado de averías), contra el simulador.</summary>
public sealed class OperationTests
{
    private static readonly byte[] Clear = ClearSetup.Clear;

    private static Task<ClearSetup> Start(Func<ServiceOptions, ServiceOptions>? configure = null) =>
        ClearSetup.Start(configure: configure);

    private static Dictionary<string, string> Results(JsonElement result) => ClearSetup.Results(result);

    private static List<string> Unmet(JsonElement prepared) => ClearSetup.Unmet(prepared);

    private static async Task<string> Error(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;

    [Fact]
    public async Task Borrar_envia_una_sola_peticion_y_dice_cuales_han_vuelto()
    {
        await using var setup = await Start();

        var prepared = await setup.Prepare();

        Assert.Empty(Unmet(prepared));
        Assert.Equal(["480A", "4A5E", "4CE0"],
            prepared.GetProperty("faults").EnumerateArray().Select(f => f.GetProperty("codeHex").GetString()).Order());
        Assert.Equal("DDE", prepared.GetProperty("module").GetString());
        Assert.Contains("No se puede deshacer", prepared.GetProperty("effect").GetString());
        var copy = await setup.Service.Get($"/api/scans/{prepared.GetProperty("copyScanId").GetInt64()}");
        Assert.Equal(3, copy.GetProperty("modules")[0].GetProperty("faults").GetArrayLength());
        Assert.Equal(0, setup.Writes);

        var key = prepared.GetProperty("key").GetString()!;
        var result = await setup.Executed(key);

        Assert.Equal("verified", result.GetProperty("outcome").GetString());
        var results = Results(result);
        Assert.Equal("returned", results["4CE0"]); // La causa sigue: vuelve, y empieza a contar de nuevo.
        Assert.Equal("cleared", results["4A5E"]);
        Assert.Equal("cleared", results["480A"]);
        Assert.Contains("2 borradas y 1 ha vuelto", result.GetProperty("message").GetString());
        Assert.Equal(1, setup.Writes);
        Assert.Equal(1, setup.Engine.ClearCount);
        var after = await setup.Service.Get($"/api/scans/{result.GetProperty("afterScanId").GetInt64()}");
        Assert.Single(after.GetProperty("modules")[0].GetProperty("faults").EnumerateArray());

        // La clave no vale dos veces.
        Assert.Equal(HttpStatusCode.Conflict, (await setup.Execute(key)).StatusCode);
        Assert.Equal(1, setup.Writes);

        var audit = (await setup.Service.Get("/api/audit")).EnumerateArray().Select(a => a.GetProperty("kind").GetString());
        Assert.Contains("borrado de averías preparado", audit);
        Assert.Contains("borrado de averías", audit);
    }

    [Theory]
    [InlineData(Misbehaviour.Silent, "unchanged")]
    [InlineData(Misbehaviour.BadChecksum, "cleared")]
    public async Task Perder_la_respuesta_da_desconocido_sin_repetir(Misbehaviour lost, string otherFault)
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        setup.Cable.Behaviour = (_, data) => data.SequenceEqual(Clear) ? lost : Misbehaviour.None;

        var result = await setup.Executed(key);

        Assert.Equal("unknown", result.GetProperty("outcome").GetString());
        Assert.Equal(1, setup.Writes); // El motor tampoco la repite.
        // La relectura dice en qué quedó: con la respuesta corrupta la centralita sí llegó a borrar.
        Assert.Equal(otherFault, Results(result)["4A5E"]);
        Assert.Contains("no se ha vuelto a enviar", result.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Si_la_centralita_se_niega_se_dice_y_no_cambia_nada()
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        setup.Cable.Behaviour = (_, data) => data.SequenceEqual(Clear) ? Misbehaviour.ConditionsNotCorrect : Misbehaviour.None;

        var result = await setup.Executed(key);

        Assert.Equal("rejected", result.GetProperty("outcome").GetString());
        Assert.All(Results(result).Values, r => Assert.Equal("unchanged", r));
        Assert.Equal(1, setup.Writes);
        Assert.Equal(0, setup.Engine.ClearCount);
    }

    [Fact]
    public async Task Con_el_motor_en_marcha_no_hay_clave_ni_escritura()
    {
        await using var setup = await Start();
        setup.Cable.Car.EngineRunning = true;

        var prepared = await setup.Prepare();

        Assert.Equal(JsonValueKind.Null, prepared.GetProperty("key").ValueKind);
        Assert.Equal(["engine"], Unmet(prepared));
        Assert.Equal(HttpStatusCode.Conflict, (await setup.Execute("0123456789ABCDEF0123456789ABCDEF")).StatusCode);
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Con_la_bateria_baja_no_se_prepara()
    {
        await using var setup = await Start();
        setup.Cable.Car.ChargerConnected = false; // 12,5 V: hay batería, pero nada que la mantenga.

        var prepared = await setup.Prepare();

        Assert.Equal(JsonValueKind.Null, prepared.GetProperty("key").ValueKind);
        Assert.Equal(["voltage"], Unmet(prepared));
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task La_tension_que_varia_durante_la_observacion_no_vale()
    {
        await using var setup = await Start(o => o with { VoltageWindow = TimeSpan.FromSeconds(1.5) });
        setup.Engine.LiveRaw[0x012C] = [0x84, 0x84]; // 13,2 V

        var preparing = setup.Prepare();
        await setup.Window.WaitFor("operation.progress",
            p => p.GetProperty("step").GetString()!.StartsWith("Comprobando la tensión", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10));
        setup.Engine.LiveRaw[0x012C] = [0x88, 0x88]; // 13,6 V
        var prepared = await preparing;

        Assert.Equal(JsonValueKind.Null, prepared.GetProperty("key").ValueKind);
        Assert.Equal(["voltage"], Unmet(prepared));
        Assert.Contains(prepared.GetProperty("conditions").EnumerateArray(),
            c => c.GetProperty("text").GetString()!.StartsWith("Tensión inestable", StringComparison.Ordinal));
    }

    [Fact]
    public async Task En_movimiento_no_se_escribe()
    {
        await using var setup = await Start();
        setup.Engine.LiveRaw[0x000D] = [0x1E]; // 30 km/h

        var response = await setup.Send(HttpMethod.Post, "/api/operations/prepare",
            new { operation = "clear-faults", module = "12" });

        // Según cuándo se haya leído la velocidad, se rechaza antes o falla la condición.
        if (response.IsSuccessStatusCode)
        {
            var prepared = await response.Content.ReadFromJsonAsync<JsonElement>(ApiJson.Options);
            Assert.Equal(JsonValueKind.Null, prepared.GetProperty("key").ValueKind);
            Assert.Contains("speed", Unmet(prepared));
        }
        else
        {
            Assert.Contains("moviendo", await Error(response));
        }

        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Si_las_condiciones_cambian_antes_de_ejecutar_no_se_envia_nada()
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        setup.Cable.Car.ChargerConnected = false;

        var result = await setup.Executed(key);

        Assert.Equal("aborted", result.GetProperty("outcome").GetString());
        Assert.StartsWith("No se ha enviado nada", result.GetProperty("message").GetString());
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Si_se_vuelve_a_conectar_la_preparacion_no_vale()
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        setup.Cable.Unplugged = true;
        await setup.Service.WaitForState("no_cable", TimeSpan.FromSeconds(10));
        setup.Cable.Unplugged = false;
        await setup.Service.WaitForState("connected", TimeSpan.FromSeconds(15));

        var result = await setup.Executed(key);

        Assert.Equal("aborted", result.GetProperty("outcome").GetString());
        Assert.Contains("conexión ha cambiado", result.GetProperty("message").GetString());
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Si_contesta_otra_centralita_no_se_escribe()
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        // Misma variante, otra pieza: como si el cable estuviera ya en otro coche.
        setup.Engine.Identification = SimulatedCar.Identification(9_999_099, 0x0040, "WB", new DateOnly(2010, 1, 4), 0x05);

        var result = await setup.Executed(key);

        Assert.Equal("aborted", result.GetProperty("outcome").GetString());
        Assert.Contains("ya no se identifica", result.GetProperty("message").GetString());
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task La_clave_caduca()
    {
        await using var setup = await Start(o => o with { OperationKeyLifetime = TimeSpan.FromMilliseconds(200) });
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        await Task.Delay(400);

        var response = await setup.Execute(key);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("caducado", await Error(response));
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Sin_confirmar_no_se_ejecuta_y_la_clave_sigue_valiendo()
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;

        Assert.Equal(HttpStatusCode.BadRequest, (await setup.Execute(key, typedName: "DSC")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await setup.Execute(key, confirmations: ["ignition"])).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await setup.Execute("otra clave")).StatusCode);
        Assert.Equal(0, setup.Writes);

        var result = await (await setup.Execute(key, typedName: " dde ")).Content.ReadFromJsonAsync<JsonElement>(ApiJson.Options);
        Assert.Equal("verified", result.GetProperty("outcome").GetString());
    }

    [Theory]
    [InlineData("01")]
    [InlineData("29")]
    [InlineData("40")] // El CAS de la demostración tiene averías.
    public async Task En_airbag_DSC_y_CAS_la_operacion_no_existe(string module)
    {
        await using var setup = await Start();

        Assert.Equal(0, (await setup.Availability(module)).GetArrayLength());
        var response = await setup.Send(HttpMethod.Post, "/api/operations/prepare", new { operation = "clear-faults", module });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Sin_averias_no_hay_nada_que_borrar()
    {
        await using var setup = await Start();

        var option = (await setup.Availability("56"))[0];

        Assert.False(option.GetProperty("available").GetBoolean());
        Assert.Equal("No hay averías que borrar.", option.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Mientras_se_prepara_no_se_escanea_ni_se_prepara_otra()
    {
        await using var setup = await Start(o => o with { VoltageWindow = TimeSpan.FromSeconds(1.5) });

        var preparing = setup.Prepare();
        await setup.Window.WaitFor("operation.progress", _ => true, TimeSpan.FromSeconds(10));
        var scan = await setup.Send(HttpMethod.Post, "/api/scans");
        var second = await setup.Send(HttpMethod.Post, "/api/operations/prepare",
            new { operation = "clear-faults", module = "17" });

        Assert.Equal(HttpStatusCode.Conflict, scan.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.NotEqual(JsonValueKind.Null, (await preparing).GetProperty("key").ValueKind);
    }

    [Fact]
    public async Task Cerrar_el_dialogo_descarta_la_clave()
    {
        await using var setup = await Start();
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;

        (await setup.Send(HttpMethod.Delete, "/api/operations/current")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await setup.Execute(key)).StatusCode);
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task La_telemetria_se_detiene_mientras_se_escribe()
    {
        await using var setup = await Start(o => o with { SettleDelay = TimeSpan.FromMilliseconds(600) });
        (await setup.Send(HttpMethod.Put, "/api/telemetry", new { parameters = new[] { "OBD_PID05_CEngDsT_tSens" } }))
            .EnsureSuccessStatusCode();
        await setup.Window.WaitFor("telemetry", t => t.GetProperty("values").EnumerateObject().Any(),
            TimeSpan.FromSeconds(10));
        var key = (await setup.Prepare()).GetProperty("key").GetString()!;
        setup.Cable.ClearRequests();

        await setup.Executed(key);

        var requests = setup.Cable.Requests.ToList();
        var write = requests.FindIndex(r => r.Data.SequenceEqual(Clear));
        Assert.Equal((byte)0x1A, requests[write + 1].Data[0]); // Lo siguiente es la relectura del módulo.
        // Y al terminar, la telemetría sigue.
        setup.Window.Forget();
        await setup.Window.WaitFor("telemetry", t => t.GetProperty("values").EnumerateObject().Any(),
            TimeSpan.FromSeconds(10));
    }

    /// <summary>Regresión: al conectar el cargador justo después de parar el motor, el motor volvía a arrancar.</summary>
    [Fact]
    public async Task Los_interruptores_del_simulador_no_se_deshacen_entre_ellos()
    {
        await using var setup = await Start();
        setup.Cable.Car.EngineRunning = true;
        setup.Cable.Car.ChargerConnected = false;

        await setup.Json(HttpMethod.Put, "/api/simulator", new { engineRunning = false });
        var state = await setup.Json(HttpMethod.Put, "/api/simulator", new { chargerConnected = true });

        Assert.False(state.GetProperty("engineRunning").GetBoolean());
        Assert.True(state.GetProperty("chargerConnected").GetBoolean());
        Assert.False(setup.Cable.Car.EngineRunning);
    }
}
