using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Security;
using ObdCarScan.Service.Session;

namespace ObdCarScan.Tests.Support;

/// <summary>El servicio arrancado como lo haría el programa, con el cable simulado.</summary>
internal sealed class RunningService : IAsyncDisposable
{
    public const string Key = "clave-de-prueba";

    private RunningService(WebApplication app, SimulatedCable cable, SimulatedAdapter adapter, string data)
    {
        App = app;
        Cable = cable;
        Adapter = adapter;
        DataDirectory = data;
        Port = new Uri(app.Urls.First()).Port;
        Http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{Port}") };
        Http.DefaultRequestHeaders.Add(LocalSecurity.KeyHeader, Key);
    }

    public WebApplication App { get; }

    public SimulatedCable Cable { get; }

    /// <summary>El del Škoda: está enchufado siempre, y solo se usa si se elige ese coche.</summary>
    public SimulatedAdapter Adapter { get; }

    public string DataDirectory { get; }

    public int Port { get; }

    public HttpClient Http { get; }

    /// <summary>Al cerrar el programa su carpeta se queda, para volver a abrirlo con los mismos datos.</summary>
    public bool KeepData { get; set; }

    public T Service<T>() where T : notnull => App.Services.GetRequiredService<T>();

    public static async Task<RunningService> Start(
        SimulatedCable? cable = null, string? profile = null, Func<ServiceOptions, ServiceOptions>? configure = null,
        OperationPolicy? policy = null, TimeProvider? time = null, Func<IServiceProvider, ICableFactory>? factory = null,
        string? data = null, WriteLock? writes = null, SimulatedAdapter? adapter = null)
    {
        data ??= Directory.CreateTempSubdirectory("obd-carscan-servicio-").FullName;
        cable ??= new SimulatedCable(DemoProfile.CreateCar());
        adapter ??= new SimulatedAdapter(SimulatedCar.CreateDemo(CarModel.Rapid)) { Listens = TimeSpan.FromMilliseconds(15) };
        var options = new ServiceOptions
        {
            Port = 0,
            DataDirectory = data,
            ProfilePath = profile ?? DemoProfile.Path,
            OpenBrowser = false,
            FixedKey = Key,
        };
        var app = ServiceHost.Create(
            configure?.Invoke(options) ?? options, factory ?? (_ => new SimulatorCableFactory(cable, writes, adapter)), policy: policy,
            time: time, writes: writes);
        await app.StartAsync();
        return new RunningService(app, cable, adapter, data);
    }

    public Task<TestWindow> OpenWindow() => TestWindow.Open(this);

    public async Task<JsonElement> Get(string path) =>
        await Http.GetFromJsonAsync<JsonElement>(path, ApiJson.Options);

    public async Task<HttpResponseMessage> Send(HttpMethod method, string path, TestWindow? window, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (window is not null)
        {
            request.Headers.Add(LocalSecurity.ClientHeader, window.ClientId);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: ApiJson.Options);
        }

        return await Http.SendAsync(request);
    }

    public async Task Connect(TestWindow window)
    {
        var response = await Send(HttpMethod.Post, "/api/session/connect", window, new { port = (string?)null });
        response.EnsureSuccessStatusCode();
        await WaitForState("connected", TimeSpan.FromSeconds(10));
    }

    public async Task<JsonElement> Session() => (await Get("/api/session")).GetProperty("session");

    public async Task WaitForState(string state, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        string last;
        do
        {
            last = (await Session()).GetProperty("state").GetString()!;
            if (last == state)
            {
                return;
            }

            await Task.Delay(50);
        }
        while (DateTime.UtcNow < until);

        Assert.Fail($"El estado es «{last}» y se esperaba «{state}».");
    }

    public async Task<JsonElement> Scan(TestWindow window, object? body = null)
    {
        var response = await Send(HttpMethod.Post, "/api/scans", window, body);
        response.EnsureSuccessStatusCode();
        var jobId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetString();
        var done = await window.WaitFor("scan.done", d => d.GetProperty("jobId").GetString() == jobId,
            TimeSpan.FromSeconds(60));
        return done;
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (!KeepData)
        {
            Directory.Delete(DataDirectory, recursive: true);
        }
    }
}

/// <summary>Una ventana del navegador: escucha, contesta a los latidos y guarda lo recibido.</summary>
internal sealed class TestWindow : IAsyncDisposable
{
    private readonly ClientWebSocket _socket;
    private readonly ConcurrentQueue<(string Type, JsonElement Data)> _messages = new();
    private readonly SemaphoreSlim _arrived = new(0);
    private readonly CancellationTokenSource _closing = new();
    private Task _listening = Task.CompletedTask;

    private TestWindow(ClientWebSocket socket) => _socket = socket;

    public string ClientId { get; private set; } = "";

    public bool Controller { get; private set; }

    /// <summary>Si deja de contestar a los latidos (una pestaña colgada).</summary>
    public bool Mute { get; set; }

    public static ClientWebSocket NewSocket(int port, string? origin, string key = RunningService.Key)
    {
        var socket = new ClientWebSocket();
        socket.Options.AddSubProtocol(LocalSecurity.Protocol);
        socket.Options.AddSubProtocol(LocalSecurity.KeyProtocolPrefix + key);
        if (origin is not null)
        {
            socket.Options.SetRequestHeader("Origin", origin);
        }

        return socket;
    }

    public static async Task<TestWindow> Open(RunningService service)
    {
        var socket = NewSocket(service.Port, $"http://127.0.0.1:{service.Port}");
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{service.Port}/ws"), CancellationToken.None);
        var window = new TestWindow(socket);
        window._listening = window.Listen();
        var hello = await window.WaitFor("hello", _ => true, TimeSpan.FromSeconds(5));
        window.ClientId = hello.GetProperty("clientId").GetString()!;
        window.Controller = hello.GetProperty("controller").GetBoolean();
        return window;
    }

    public async Task Send(object message) => await _socket.SendAsync(
        JsonSerializer.SerializeToUtf8Bytes(message, ApiJson.Options), WebSocketMessageType.Text, true, CancellationToken.None);

    public async Task<JsonElement> WaitFor(string type, Func<JsonElement, bool> match, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            while (_messages.TryDequeue(out var message))
            {
                if (message.Type == type && match(message.Data))
                {
                    return message.Data;
                }
            }

            var left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || !await _arrived.WaitAsync(left))
            {
                throw new TimeoutException($"No llegó el mensaje «{type}».");
            }
        }
    }

    public void Forget() => _messages.Clear();

    private async Task Listen()
    {
        var buffer = new byte[1 << 20];
        try
        {
            while (!_closing.IsCancellationRequested)
            {
                var length = 0;
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer, length, buffer.Length - length),
                        _closing.Token);
                    length += result.Count;
                }
                while (!result.EndOfMessage);

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                using var document = JsonDocument.Parse(Encoding.UTF8.GetString(buffer, 0, length));
                var type = document.RootElement.GetProperty("type").GetString()!;
                var data = document.RootElement.GetProperty("data").Clone();
                if (type == "ping")
                {
                    if (!Mute)
                    {
                        await Send(new { v = 1, type = "heartbeat" });
                    }

                    continue;
                }

                if (type == "control")
                {
                    Controller = data.GetProperty("controller").GetBoolean();
                }

                _messages.Enqueue((type, data));
                _arrived.Release();
            }
        }
        catch (Exception e) when (e is OperationCanceledException or WebSocketException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_socket.State == WebSocketState.Open)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            }
            catch (Exception e) when (e is OperationCanceledException or WebSocketException)
            {
            }
        }

        await _closing.CancelAsync();
        await _listening;
        _socket.Dispose();
        _closing.Dispose();
    }
}
