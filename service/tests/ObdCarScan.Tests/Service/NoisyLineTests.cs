using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>
/// Una línea muy mala: respuestas dañadas, cortadas, repetidas, ajenas, tardías y basura, al azar pero siempre las mismas para
/// cada semilla. El escaneo termina, no se inventa nada y nunca sale otra cosa que lecturas.
/// </summary>
public sealed class NoisyLineTests
{
    /// <summary>Lo que llega tras una petición, o null para la respuesta normal.</summary>
    private static List<SimulatedFrame>? Noise(Random random, SimulatedCar car, byte target, byte[] request)
    {
        if (target == 0xEF || random.NextDouble() > 0.35)
        {
            return null;
        }

        var good = car.Ecu(target).Respond(request);
        if (good is null)
        {
            return null;
        }

        byte[] answer = [.. good];
        var frame = BmwFastFrame.Response(target, answer);
        switch (random.Next(7))
        {
            case 0: // Un bit cambiado en cualquier sitio.
                frame[random.Next(frame.Length)] ^= (byte)(1 << random.Next(8));
                return [new SimulatedFrame(TimeSpan.Zero, frame)];
            case 1: // Cortada.
                return [new SimulatedFrame(TimeSpan.Zero, frame[..random.Next(1, frame.Length)])];
            case 2: // Repetida.
                return [new SimulatedFrame(TimeSpan.Zero, frame), new SimulatedFrame(TimeSpan.FromMilliseconds(random.Next(3)), frame)];
            case 3: // Antes contesta otra centralita.
                return [SimulatedFrame.From((byte)(target + 1), 0, answer), new SimulatedFrame(TimeSpan.FromMilliseconds(2), frame)];
            case 4: // Antes llega la respuesta a otra pregunta.
                return [SimulatedFrame.From(target, 0, 0x7F, 0x99, 0x11), new SimulatedFrame(TimeSpan.FromMilliseconds(2), frame)];
            case 5: // Basura en su lugar.
                var garbage = new byte[random.Next(1, 40)];
                random.NextBytes(garbage);
                return [new SimulatedFrame(TimeSpan.Zero, garbage)];
            default: // Tarde, cuando ya se ha dejado de esperar.
                return [new SimulatedFrame(TimeSpan.FromMilliseconds(1300), frame)];
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task El_escaneo_termina_sin_inventar_averias_ni_mandar_nada_raro(int seed)
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var truth = Faults(await service.Get($"/api/scans/{(await service.Scan(window)).GetProperty("scanId").GetInt64()}"));
        window.Forget();
        var random = new Random(seed);
        var spoiled = 0;
        service.Cable.Script = (target, request) =>
        {
            var noise = Noise(random, service.Cable.Car, target, request);
            spoiled += noise is null ? 0 : 1;
            return noise;
        };

        var done = await service.Scan(window);

        service.Cable.Script = null;
        Assert.True(spoiled > 5, $"Solo se han estropeado {spoiled} respuestas.");
        Assert.DoesNotContain("interno", done.GetProperty("problem").GetString() ?? "", StringComparison.OrdinalIgnoreCase);
        var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");
        foreach (var (module, faults) in Faults(scan))
        {
            // Null es «no se pudo leer», y se dice; una lista tiene que ser la de verdad.
            if (faults is not null)
            {
                Assert.Equal(truth[module], faults);
            }
        }

        Assert.All(service.Cable.Requests, r => Assert.Equal(OperationClass.Read, HardLimits.Shape(r.Data)));
        // Y al limpiarse la línea, todo vuelve a ser como era.
        window.Forget();
        await service.WaitForState("connected", TimeSpan.FromSeconds(20));
        var after = Faults(await service.Get($"/api/scans/{(await service.Scan(window)).GetProperty("scanId").GetInt64()}"));
        Assert.Equal(truth, after);
    }

    private static Dictionary<int, string?> Faults(JsonElement scan) => scan.GetProperty("modules").EnumerateArray()
        .Where(m => m.GetProperty("status").GetString() != "not_installed")
        .ToDictionary(m => m.GetProperty("address").GetInt32(), m => m.GetProperty("faults").ValueKind == JsonValueKind.Null
            ? null
            : string.Join(' ', m.GetProperty("faults").EnumerateArray().Select(f => $"{f.GetProperty("codeHex").GetString()}:{f.GetProperty("status").GetProperty("raw").GetInt32():X2}").Order()));
}
