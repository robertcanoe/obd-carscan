using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using ObdCarScan.Service.Api;

namespace ObdCarScan.Service.Realtime;

/// <summary>
/// Las ventanas abiertas. Solo una tiene el control; las demás miran. Cada una contesta al latido que
/// envía el servicio cada segundo: así el navegador no la da por dormida y el servicio sabe cuándo no
/// queda nadie mirando.
/// </summary>
public sealed class ClientHub : IDisposable
{
    public const int ProtocolVersion = 1;

    /// <summary>
    /// Una ventana que no contesta en este tiempo se da por ida. Es amplio porque la aplicación solo lee: un navegador atascado unos
    /// segundos no hace daño, y cortar por eso un escaneo sí molesta. Mover un componente pediría un latido mucho más estricto.
    /// </summary>
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Margen para que recargar la página, o un corte del que la interfaz se recupera al cabo de un segundo, no cuente como que se ha
    /// ido todo el mundo.
    /// </summary>
    private static readonly TimeSpan LeaveGrace = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan TickPeriod = TimeSpan.FromMilliseconds(250);

    private sealed class Client(string id, WebSocket socket, long order)
    {
        public string Id { get; } = id;

        public WebSocket Socket { get; } = socket;

        public long Order { get; } = order;

        public DateTimeOffset LastSeen { get; set; }

        public Channel<byte[]> Outbox { get; } = Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    }

    private readonly ConcurrentDictionary<string, Client> _clients = new();
    private readonly Lock _gate = new();
    private readonly TimeProvider _time;
    private readonly ITimer _timer;
    private string? _controller;
    private long _order;
    private DateTimeOffset? _emptySince;
    private DateTimeOffset _lastPing;

    public ClientHub(TimeProvider time)
    {
        _time = time;
        _timer = time.CreateTimer(_ => Tick(), null, TickPeriod, TickPeriod);
    }

    /// <summary>Se ha ido la última ventana (pasado el margen).</summary>
    public event Action? LastClientLeft;

    /// <summary>Hay alguien mirando, o se acaba de ir y aún puede volver.</summary>
    public bool HasClients
    {
        get
        {
            lock (_gate)
            {
                return !_clients.IsEmpty || _emptySince is not null;
            }
        }
    }

    public bool IsController(string? clientId)
    {
        lock (_gate)
        {
            return clientId is not null && clientId == _controller;
        }
    }

    /// <summary>Atiende una ventana hasta que se cierra.</summary>
    /// <param name="welcome">Primer mensaje, con el estado actual.</param>
    public async Task Serve(WebSocket socket, Func<string, bool, object> welcome, CancellationToken cancellationToken)
    {
        Client client;
        lock (_gate)
        {
            client = new Client(Guid.NewGuid().ToString("N"), socket, ++_order) { LastSeen = _time.GetUtcNow() };
            _clients[client.Id] = client;
            _controller ??= client.Id;
            _emptySince = null;
        }

        using var closing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Send(client, "hello", welcome(client.Id, IsController(client.Id)));
        var sending = SendLoop(client, closing.Token);
        try
        {
            await ReceiveLoop(client, closing.Token);
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException
                                  or JsonException or ObjectDisposedException)
        {
            // La ventana se ha cerrado sin despedirse o ha enviado algo ilegible.
        }
        finally
        {
            Remove(client);
            client.Outbox.Writer.TryComplete();
            await closing.CancelAsync();
            await sending;
        }
    }

    public void Publish(string type, object? data)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        var message = Encode(type, data);
        foreach (var client in _clients.Values)
        {
            client.Outbox.Writer.TryWrite(message);
        }
    }

    private static byte[] Encode(string type, object? data) =>
        JsonSerializer.SerializeToUtf8Bytes(new { v = ProtocolVersion, type, data }, ApiJson.Options);

    private static void Send(Client client, string type, object? data) =>
        client.Outbox.Writer.TryWrite(Encode(type, data));

    private static async Task SendLoop(Client client, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in client.Outbox.Reader.ReadAllAsync(cancellationToken))
            {
                await client.Socket.SendAsync(message, WebSocketMessageType.Text, true, cancellationToken);
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException
                                  or ObjectDisposedException)
        {
            // Se cierra por el lado de recepción.
        }
    }

    private async Task ReceiveLoop(Client client, CancellationToken cancellationToken)
    {
        var buffer = new byte[4096];
        while (client.Socket.State == WebSocketState.Open)
        {
            var length = 0;
            ValueWebSocketReceiveResult result;
            do
            {
                if (length == buffer.Length)
                {
                    return; // Los mensajes de la interfaz son pequeños.
                }

                result = await client.Socket.ReceiveAsync(buffer.AsMemory(length), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await client.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken);
                    return;
                }

                length += result.Count;
            }
            while (!result.EndOfMessage);

            using var message = JsonDocument.Parse(buffer.AsMemory(0, length));
            client.LastSeen = _time.GetUtcNow();
            if (message.RootElement.ValueKind == JsonValueKind.Object
                && message.RootElement.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String && type.GetString() == "control.take")
            {
                TakeControl(client.Id);
            }
        }
    }

    private void TakeControl(string clientId)
    {
        lock (_gate)
        {
            _controller = clientId;
        }

        AnnounceControl();
    }

    private void AnnounceControl()
    {
        foreach (var client in _clients.Values)
        {
            Send(client, "control", new { controller = IsController(client.Id) });
        }
    }

    private void Remove(Client client)
    {
        var passControl = false;
        lock (_gate)
        {
            if (!_clients.TryRemove(client.Id, out _))
            {
                return;
            }

            if (_controller == client.Id)
            {
                _controller = _clients.Values.OrderBy(c => c.Order).FirstOrDefault()?.Id;
                passControl = _controller is not null;
            }

            if (_clients.IsEmpty)
            {
                _emptySince = _time.GetUtcNow();
            }
        }

        if (passControl)
        {
            AnnounceControl();
        }
    }

    private void Tick()
    {
        var now = _time.GetUtcNow();
        // Si el reloj se atrasa, se avisa ya: esperar a que alcance la hora de antes dejaría a la ventana sin noticias.
        var ping = now - _lastPing >= TimeSpan.FromSeconds(1) || now < _lastPing;
        if (ping)
        {
            _lastPing = now;
        }

        foreach (var client in _clients.Values)
        {
            if (now - client.LastSeen > HeartbeatTimeout)
            {
                client.Socket.Abort();
                Remove(client);
            }
            else if (ping)
            {
                Send(client, "ping", null);
            }
        }

        var left = false;
        lock (_gate)
        {
            if (_emptySince is { } since && now - since >= LeaveGrace && _clients.IsEmpty)
            {
                _emptySince = null;
                left = true;
            }
        }

        if (left)
        {
            LastClientLeft?.Invoke();
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        foreach (var client in _clients.Values)
        {
            client.Socket.Abort();
        }
    }
}
