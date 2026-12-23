using System.Net.Http.Json;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Service;
using ObdCarScan.Service.Api;

namespace ObdCarScan.Tests.Support;

/// <summary>
/// Un coche simulado, parado y con el cargador puesto, y el cierre de escritura abierto: listo para borrar averías. En el
/// programa el cierre está siempre echado (<see cref="OpenWrites"/>).
/// </summary>
internal sealed record ClearSetup(RunningService Service, TestWindow Window) : IAsyncDisposable
{
    public static readonly byte[] Clear = [0x14, 0xFF, 0xFF];

    public SimulatedCable Cable => Service.Cable;

    public SimulatedEcu Engine => Cable.Car.Ecu(0x12);

    public int Writes => Cable.Requests.Count(r => r.Data.SequenceEqual(Clear));

    /// <param name="simulate">False: como con un coche de verdad, con todas sus exigencias.</param>
    /// <param name="locked">Con el cierre de escritura echado, como en el programa.</param>
    public static async Task<ClearSetup> Start(
        bool simulate = true, Func<ServiceOptions, ServiceOptions>? configure = null, SimulatedCar? car = null,
        IEnumerable<string>? documented = null, bool locked = false)
    {
        var cable = new SimulatedCable(car ?? DemoProfile.CreateCar());
        cable.Car.EngineRunning = false;
        cable.Car.ChargerConnected = true;
        var service = await RunningService.Start(cable, policy: simulate ? null : Documented(documented),
            writes: locked ? null : OpenWrites.Lock, configure: o =>
        {
            var fast = o with
            {
                Simulate = simulate,
                VoltageWindow = TimeSpan.FromMilliseconds(300),
                VoltageSampling = TimeSpan.FromMilliseconds(50),
                SettleDelay = TimeSpan.FromMilliseconds(10),
            };
            return configure?.Invoke(fast) ?? fast;
        });
        var window = await service.OpenWindow();
        await service.Connect(window);
        await service.Scan(window);
        return new ClearSetup(service, window);
    }

    /// <summary>La política de verdad, con las huellas de las tablas inventadas de la demostración.</summary>
    private static OperationPolicy Documented(IEnumerable<string>? variants) => new(PolicyDocument.LoadEmbedded() with
    {
        DocumentedVariants = (variants ?? ["d71n47c0", "ekpm60_3", "ulf2_hi", "ihka87"])
            .ToDictionary(sgbd => sgbd, sgbd => DemoProfile.Variant(sgbd).Fingerprint),
    });

    public Task<HttpResponseMessage> Send(HttpMethod method, string path, object? body = null) =>
        Service.Send(method, path, Window, body);

    public async Task<JsonElement> Json(HttpMethod method, string path, object? body = null)
    {
        var response = await Send(method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var text = await response.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonSerializer.Deserialize<JsonElement>(text);
    }

    public Task<JsonElement> Prepare(string module = "12") =>
        Json(HttpMethod.Post, "/api/operations/prepare", new { operation = "clear-faults", module });

    /// <returns>Por qué no se puede ni preparar.</returns>
    public async Task<string> Refused(string module = "12")
    {
        var response = await Send(HttpMethod.Post, "/api/operations/prepare", new { operation = "clear-faults", module });
        Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString()!;
    }

    public Task<HttpResponseMessage> Execute(string key, string typedName = "DDE", string[]? confirmations = null) =>
        Send(HttpMethod.Post, "/api/operations/execute",
            new { key, confirmations = confirmations ?? ["ignition", "parked", "charger"], typedName });

    public async Task<JsonElement> Executed(string key, string typedName = "DDE") =>
        await (await Execute(key, typedName)).Content.ReadFromJsonAsync<JsonElement>(ApiJson.Options);

    public async Task<JsonElement> Availability(string module) => await Service.Get($"/api/operations/{module}");

    /// <summary>Todo lo que hay que comprobar en un coche antes de poder escribir en él.</summary>
    public async Task Qualify()
    {
        await LampTest();
        await Json(HttpMethod.Put, "/api/milestones/hito2",
            new { intervalsMatch = true, lampTestMatch = true, scanMatches = true, engineCodesMatch = false });
        await Json(HttpMethod.Put, "/api/milestones/charger", new { available = true });
        await SeeItMoving();
        foreach (var name in new[] { "IUBAT2", "OBD_PID0D_VehV_vSens", "INMOT" })
        {
            await Json(HttpMethod.Put, $"/api/parameters/{name}/validation", new { validated = true });
        }
    }

    /// <summary>La avería de una bombilla: aparece en una lectura del FRM y desaparece en la siguiente.</summary>
    public async Task LampTest()
    {
        var lamp = new SimulatedFault(0x9CC0, 0x61);
        Cable.Car.Ecu(0x72).Faults.Add(lamp);
        await Service.Scan(Window, new { modules = new[] { "72" } });
        Cable.Car.Ecu(0x72).Faults.Remove(lamp);
        Window.Forget();
        await Service.Scan(Window, new { modules = new[] { "72" } });
    }

    /// <summary>Un paseo: velocidad y régimen por encima de cero, y otra vez parado.</summary>
    public async Task SeeItMoving()
    {
        Cable.Car.EngineRunning = true;
        Engine.LiveRaw[0x000D] = [0x1E];
        await Json(HttpMethod.Put, "/api/telemetry", new { parameters = new[] { "INMOT" } });
        Window.Forget();
        await Window.WaitFor("telemetry", t => t.GetProperty("values").TryGetProperty("OBD_PID0D_VehV_vSens", out var speed)
            && speed.GetDouble() > 20, TimeSpan.FromSeconds(10));
        Engine.LiveRaw.TryRemove(0x000D, out _);
        Cable.Car.EngineRunning = false;
        await Json(HttpMethod.Delete, "/api/telemetry");
        await Window.WaitFor("session", s => !s.GetProperty("moving").GetBoolean(), TimeSpan.FromSeconds(10));
    }

    public static Dictionary<string, string> Results(JsonElement result) => result.GetProperty("faults").EnumerateArray()
        .ToDictionary(f => f.GetProperty("codeHex").GetString()!, f => f.GetProperty("result").GetString()!);

    public static List<string> Unmet(JsonElement prepared) => prepared.GetProperty("conditions").EnumerateArray()
        .Where(c => !c.GetProperty("met").GetBoolean())
        .Select(c => c.GetProperty("id").GetString()!)
        .ToList();

    public async ValueTask DisposeAsync()
    {
        await Window.DisposeAsync();
        await Service.DisposeAsync();
    }
}
