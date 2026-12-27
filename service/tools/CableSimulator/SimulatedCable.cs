using System.Diagnostics;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Engine;

namespace ObdCarScan.CableSimulator;

/// <summary>Las situaciones de comunicación de la sección 3.5 del roadmap.</summary>
public enum Misbehaviour
{
    None,
    /// <summary><c>7F xx 78</c> y la respuesta más tarde.</summary>
    Pending,
    /// <summary><c>7F xx 22</c>: condiciones no cumplidas.</summary>
    ConditionsNotCorrect,
    /// <summary><c>7F xx 11</c>: servicio no admitido.</summary>
    ServiceNotSupported,
    /// <summary>No contesta nadie.</summary>
    Silent,
    BadChecksum,
    Truncated,
}

/// <summary>Una petición que llegó al cable.</summary>
/// <param name="At">Cuándo, desde que se creó el cable.</param>
public sealed record SimulatedRequest(byte Target, byte[] Data, TimeSpan At);

/// <summary>Un telegrama que llega por el cable al cabo de un tiempo.</summary>
public sealed record SimulatedFrame(TimeSpan Delay, byte[] Bytes)
{
    /// <summary>Respuesta de una centralita, con cabecera y suma.</summary>
    public static SimulatedFrame From(byte source, int delayMs, params byte[] data) =>
        new(TimeSpan.FromMilliseconds(delayMs), BmwFastFrame.Response(source, data));
}

/// <summary>
/// Un cable K+DCAN con un coche detrás. Devuelve el eco de cada telegrama, como el real, y después
/// las respuestas de las centralitas. Se puede desenchufar y hacer fallar a voluntad.
/// </summary>
/// <remarks>
/// Como en un puerto serie de verdad, vaciar la entrada solo tira lo que ya ha llegado: una respuesta tardía llega
/// igualmente, y puede hacerlo en mitad de la petición siguiente.
/// </remarks>
public sealed class SimulatedCable : IVirtualSerialPort
{
    private readonly object _lock = new();
    private readonly List<(long AvailableAt, byte[] Bytes)> _pending = [];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<byte> _input = [];
    private readonly List<SimulatedRequest> _requests = [];

    private volatile SimulatedCar _car;

    public SimulatedCable(SimulatedCar car) => _car = car;

    /// <summary>El coche en el que está enchufado; se puede pasar a otro.</summary>
    public SimulatedCar Car
    {
        get => _car;
        set => _car = value;
    }

    /// <summary>Cable fuera del USB: ni abre ni envía.</summary>
    public bool Unplugged { get; set; }

    /// <summary>Recién desenchufado: ya no funciona, pero el sistema todavía enseña su puerto.</summary>
    public bool StillListed { get; set; }

    /// <summary>Cable fuera de la toma OBD: el USB sigue ahí, pero ni siquiera hay eco.</summary>
    public bool NoVehicleSupply { get; set; }

    /// <summary>
    /// Cuántos de los próximos telegramas se pierden enteros por el camino: ni llegan al coche ni vuelve su eco. Es lo que pasa si
    /// el chip del cable se come un byte.
    /// </summary>
    public int Losing { get; set; }

    /// <summary>Con el contacto quitado nadie contesta.</summary>
    public bool IgnitionOn { get; set; } = true;

    /// <summary>Decide cómo responde a cada petición (dirección y datos).</summary>
    public Func<byte, byte[], Misbehaviour>? Behaviour { get; set; }

    /// <summary>
    /// Decide exactamente qué llega tras cada petición, o devuelve null para el comportamiento normal. Sirve para las
    /// respuestas tardías, repetidas o ajenas.
    /// </summary>
    public Func<byte, byte[], IReadOnlyList<SimulatedFrame>?>? Script { get; set; }

    /// <summary>Tiempo que tarda en volver el eco: hasta entonces puede colarse una respuesta rezagada.</summary>
    public TimeSpan EchoDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Tiempo que tarda una centralita en contestar.</summary>
    public TimeSpan ResponseDelay { get; set; } = TimeSpan.Zero;

    public TimeSpan PendingDelay { get; set; } = TimeSpan.FromMilliseconds(600);

    public int OpenCount { get; private set; }

    public IReadOnlyList<SimulatedRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    public void ClearRequests()
    {
        lock (_lock)
        {
            _requests.Clear();
        }
    }

    public bool Open()
    {
        if (Unplugged)
        {
            return false;
        }

        OpenCount++;
        Forget();
        return true;
    }

    public void Close() => Forget();

    public bool Configure() => !Unplugged;

    private void Forget()
    {
        lock (_lock)
        {
            _pending.Clear();
            _input.Clear();
        }
    }

    public void DiscardInput()
    {
        lock (_lock)
        {
            Arrive();
            _input.Clear();
        }
    }

    /// <summary>Pasa a la entrada lo que ya debería haber llegado, en su orden.</summary>
    private void Arrive()
    {
        var now = Stopwatch.GetTimestamp();
        foreach (var arrived in _pending.Where(p => p.AvailableAt <= now).OrderBy(p => p.AvailableAt).ToList())
        {
            _input.AddRange(arrived.Bytes);
            _pending.Remove(arrived);
        }
    }

    public bool Write(ReadOnlySpan<byte> data)
    {
        if (Unplugged)
        {
            return false;
        }

        lock (_lock)
        {
            Arrive();
            if (Losing > 0)
            {
                Losing--;
                return true;
            }

            var now = Stopwatch.GetTimestamp();
            if (!NoVehicleSupply)
            {
                if (EchoDelay == TimeSpan.Zero)
                {
                    _input.AddRange(data.ToArray());
                }
                else
                {
                    Enqueue(now + Ticks(EchoDelay), data.ToArray());
                }
            }

            if (!TryReadRequest(data, out var target, out var request))
            {
                return true;
            }

            _requests.Add(new SimulatedRequest(target, request, _clock.Elapsed));
            if (NoVehicleSupply || !IgnitionOn)
            {
                return true;
            }

            if (Script?.Invoke(target, request) is { } frames)
            {
                foreach (var frame in frames)
                {
                    Enqueue(now + Ticks(frame.Delay), frame.Bytes);
                }

                return true;
            }

            var delay = now + Ticks(ResponseDelay);
            foreach (var ecu in Car.Targets(target))
            {
                Answer(ecu, request, delay);
            }
        }

        return true;
    }

    public bool Read(Span<byte> buffer, int timeoutMs, int interByteTimeoutMs)
    {
        var deadline = Stopwatch.GetTimestamp() + Ticks(TimeSpan.FromMilliseconds(timeoutMs));
        while (true)
        {
            if (Unplugged)
            {
                return false;
            }

            lock (_lock)
            {
                Arrive();
                if (_input.Count >= buffer.Length)
                {
                    for (var i = 0; i < buffer.Length; i++)
                    {
                        buffer[i] = _input[i];
                    }

                    _input.RemoveRange(0, buffer.Length);
                    return true;
                }
            }

            if (Stopwatch.GetTimestamp() >= deadline)
            {
                return false;
            }

            Thread.Sleep(1);
        }
    }

    private void Answer(SimulatedEcu ecu, byte[] request, long at)
    {
        var behaviour = Behaviour?.Invoke(ecu.Address, request) ?? Misbehaviour.None;
        switch (behaviour)
        {
            case Misbehaviour.Silent:
                return;
            case Misbehaviour.ConditionsNotCorrect:
                Enqueue(at, BmwFastFrame.Response(ecu.Address, [0x7F, request[0], 0x22]));
                return;
            case Misbehaviour.ServiceNotSupported:
                Enqueue(at, BmwFastFrame.Response(ecu.Address, [0x7F, request[0], 0x11]));
                return;
        }

        var answer = ecu.Respond(request);
        if (answer is null)
        {
            return;
        }

        var frame = BmwFastFrame.Response(ecu.Address, answer);
        switch (behaviour)
        {
            case Misbehaviour.Pending:
                Enqueue(at, BmwFastFrame.Response(ecu.Address, [0x7F, request[0], 0x78]));
                Enqueue(at + Ticks(PendingDelay), frame);
                return;
            case Misbehaviour.BadChecksum:
                frame[^1]++;
                break;
            case Misbehaviour.Truncated:
                frame = frame[..Math.Max(4, frame.Length - 3)];
                break;
        }

        Enqueue(at, frame);
    }

    private void Enqueue(long availableAt, byte[] bytes) => _pending.Add((availableAt, bytes));

    private static bool TryReadRequest(ReadOnlySpan<byte> frame, out byte target, out byte[] data)
    {
        target = 0;
        data = [];
        if (frame.Length < 5 || BmwFastFrame.Checksum(frame[..^1]) != frame[^1])
        {
            return false;
        }

        var length = frame[0] & 0x3F;
        var header = 3;
        if (length == 0)
        {
            length = frame[3];
            header = 4;
        }

        if (frame.Length != header + length + 1)
        {
            return false;
        }

        target = frame[1];
        data = frame.Slice(header, length).ToArray();
        return data.Length > 0;
    }

    private static long Ticks(TimeSpan span) => (long)(span.TotalSeconds * Stopwatch.Frequency);
}
