using System.Net;
using System.Net.WebSockets;
using ObdCarScan.Service.Security;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>T-106: seguridad del servicio local.</summary>
public sealed class SecurityTests
{
    [Fact]
    public async Task Solo_escucha_en_127_0_0_1()
    {
        await using var service = await RunningService.Start();
        Assert.All(service.App.Urls, url => Assert.StartsWith("http://127.0.0.1:", url, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, null, null, HttpStatusCode.Unauthorized)]
    [InlineData("otra-clave", null, null, HttpStatusCode.Unauthorized)]
    [InlineData(RunningService.Key, "evil.example:{port}", null, HttpStatusCode.Forbidden)]
    [InlineData(RunningService.Key, "127.0.0.1:1", null, HttpStatusCode.Forbidden)]
    [InlineData(RunningService.Key, null, "https://evil.example", HttpStatusCode.Forbidden)]
    [InlineData(RunningService.Key, null, "null", HttpStatusCode.Forbidden)]
    [InlineData(RunningService.Key, "localhost:{port}", "http://localhost:{port}", HttpStatusCode.OK)]
    public async Task Sin_clave_o_con_otro_host_u_origen_no_se_entra(
        string? key, string? host, string? origin, HttpStatusCode expected)
    {
        await using var service = await RunningService.Start();
        using var client = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{service.Port}/api/session");
        if (key is not null)
        {
            request.Headers.Add(LocalSecurity.KeyHeader, key);
        }

        if (host is not null)
        {
            request.Headers.Host = host.Replace("{port}", service.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin.Replace("{port}", service.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
        }

        var response = await client.SendAsync(request);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData("https://evil.example", RunningService.Key, HttpStatusCode.Forbidden)]
    [InlineData(null, RunningService.Key, HttpStatusCode.Forbidden)]
    [InlineData("http://127.0.0.1:{port}", "mala", HttpStatusCode.Unauthorized)]
    public async Task El_WebSocket_exige_origen_propio_y_clave(string? origin, string key, HttpStatusCode expected)
    {
        await using var service = await RunningService.Start();
        using var socket = TestWindow.NewSocket(service.Port,
            origin?.Replace("{port}", service.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), key);
        socket.Options.CollectHttpResponseDetails = true;
        await Assert.ThrowsAsync<WebSocketException>(() =>
            socket.ConnectAsync(new Uri($"ws://127.0.0.1:{service.Port}/ws"), CancellationToken.None));
        Assert.Equal(expected, socket.HttpStatusCode);
    }

    [Fact]
    public async Task Solo_la_ventana_con_control_puede_cambiar_cosas()
    {
        await using var service = await RunningService.Start();
        var first = await service.OpenWindow();
        await using var second = await service.OpenWindow();
        Assert.True(first.Controller);
        Assert.False(second.Controller);

        var refused = await service.Send(HttpMethod.Post, "/api/session/connect", second, new { });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await service.Send(HttpMethod.Post, "/api/scans", null)).StatusCode);
        Assert.Empty(service.Cable.Requests);

        await first.DisposeAsync();
        await second.WaitFor("control", d => d.GetProperty("controller").GetBoolean(), TimeSpan.FromSeconds(5));
        await service.Connect(second);
    }
}
