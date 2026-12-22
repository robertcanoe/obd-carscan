using System.Diagnostics;
using ObdCarScan.CableSimulator;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>T-104: estados de la conexión.</summary>
public sealed class SessionTests
{
    [Fact]
    public async Task Nunca_dice_conectado_sin_respuesta_de_una_centralita()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar()) { IgnitionOn = false };
        await using var service = await RunningService.Start(cable);
        await using var window = await service.OpenWindow();

        var response = await service.Send(HttpMethod.Post, "/api/session/connect", window, new { });
        response.EnsureSuccessStatusCode();
        await service.WaitForState("car_silent", TimeSpan.FromSeconds(10));
        await Task.Delay(3000);
        Assert.Equal("car_silent", (await service.Session()).GetProperty("state").GetString());

        cable.IgnitionOn = true;
        await service.WaitForState("connected", TimeSpan.FromSeconds(10));
        // Con la DDE identificada, el sondeo en reposo lee la tensión.
        await window.WaitFor("session", s => s.GetProperty("voltage").ValueKind == System.Text.Json.JsonValueKind.Number,
            TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Desenchufar_el_cable_se_refleja_y_se_recupera_solo()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);

        var clock = Stopwatch.StartNew();
        service.Cable.Unplugged = true;
        await service.WaitForState("no_cable", TimeSpan.FromSeconds(3));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"Tardó {clock.Elapsed}");
        Assert.Contains("desconectado", (await service.Session()).GetProperty("problem").GetString(),
            StringComparison.OrdinalIgnoreCase);

        await Task.Delay(2500);
        service.Cable.Unplugged = false;
        await service.WaitForState("connected", TimeSpan.FromSeconds(10));
    }
}
