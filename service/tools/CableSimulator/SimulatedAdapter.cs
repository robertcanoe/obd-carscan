using System.Diagnostics;
using System.Globalization;
using System.Text;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;

namespace ObdCarScan.CableSimulator;

/// <summary>
/// Un adaptador OBDLink EX con un coche detrás. Se comporta como el de un registro publicado de uno de verdad en otro coche del grupo:
/// devuelve cada letra según la recibe, no hace nada hasta el retorno de carro, sigue escuchando un rato después de cada respuesta y
/// cualquier letra lo interrumpe. Se puede desenchufar y hacer fallar a voluntad.
/// </summary>
public sealed class SimulatedAdapter(SimulatedCar car)
{
    private const int CarriageReturnRepeats = 1;

    private readonly object _lock = new();
    private readonly List<(long At, string Text, bool Ready)> _pending = [];
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _line = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<SimulatedRequest> _requests = [];
    private readonly List<string> _commands = [];

    private volatile SimulatedCar _car = car;
    private string _last = "";
    private bool _headers;
    private bool _spaces = true;
    private bool _can;
    private bool _formatting = true;
    private bool _flowControl = true;
    private int _header = 0x7DF;
    private int? _filter;
    private int _flowHeader;
    private string _flowData = "";
    private int _flowMode;

    /// <summary>El coche en el que está enchufado; se puede pasar a otro.</summary>
    public SimulatedCar Car
    {
        get => _car;
        set => _car = value;
    }

    public string Firmware { get; set; } = "STN2232 v5.12.4";

    /// <summary>Null como en un ELM327, que no lo dice.</summary>
    public string? Device { get; set; } = "OBDLink EX r2.7.1";

    /// <summary>Un número de serie claramente falso.</summary>
    public string? Serial { get; set; } = "000000000001";

    public int Speed { get; set; } = 115_200;

    /// <summary>Órdenes que no entiende, como les pasa a muchas copias del ELM327.</summary>
    public HashSet<string> Missing { get; } = new(StringComparer.Ordinal);

    /// <summary>Fuera del USB.</summary>
    public bool Unplugged { get; set; }

    /// <summary>Recién desenchufado: ya no funciona, pero el sistema todavía enseña su puerto.</summary>
    public bool StillListed { get; set; }

    /// <summary>En la toma del coche. Solo en el USB funciona igual, pero no hay nadie en la red.</summary>
    public bool InCar { get; set; } = true;

    /// <summary>Dentro del coche, pero sin llegar a su red: el fallo que el fabricante reconoce en algunos.</summary>
    public bool Deaf { get; set; }

    /// <summary>Con el contacto quitado nadie contesta.</summary>
    public bool IgnitionOn { get; set; } = true;

    /// <summary>
    /// Cuánto escucha después de la última trama. El de verdad, un segundo; aquí menos, para no alargar cada búsqueda.
    /// </summary>
    public TimeSpan Listens { get; set; } = TimeSpan.FromMilliseconds(120);

    /// <summary>Tiempo que tarda una centralita en contestar.</summary>
    public TimeSpan ResponseDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Tiempo que pasa entre el «ocupada» y la respuesta.</summary>
    public TimeSpan PendingDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Enseña también los bytes de relleno de las tramas cortas.</summary>
    public bool ShowsPadding { get; set; }

    /// <summary>La letra que interrumpe se queda en la línea siguiente, como en un ELM327.</summary>
    public bool KeepsInterruption { get; set; }

    /// <summary>Lo que oye en lugar de cada letra: para estropear lo que llega por el cable.</summary>
    public Func<char, char>? Mishears { get; set; }

    /// <summary>Decide cómo responde a cada petición (centralita y datos).</summary>
    public Func<byte, byte[], Misbehaviour>? Behaviour { get; set; }

    /// <summary>Cambia las líneas con las que contesta a una petición; null para las normales.</summary>
    public Func<byte, byte[], IReadOnlyList<string>, IReadOnlyList<string>?>? Script { get; set; }

    /// <summary>Cada línea que ha dado por terminada, también las que rechaza; vacía si solo ha llegado un retorno de carro.</summary>
    public Action<string>? LineHeard { get; set; }

    public int OpenCount { get; private set; }

    /// <summary>Ha recibido un retorno de carro suelto, que en uno de verdad repite la última petición.</summary>
    public int Repeated { get; private set; }

    /// <summary>Le ha tocado buscar el protocolo del coche, y eso manda peticiones por su cuenta.</summary>
    public bool Searched { get; private set; }

    /// <summary>Las peticiones que han llegado al coche.</summary>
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

    /// <summary>Las órdenes que ha obedecido.</summary>
    public IReadOnlyList<string> Commands
    {
        get
        {
            lock (_lock)
            {
                return [.. _commands];
            }
        }
    }

    public void ClearRequests()
    {
        lock (_lock)
        {
            _requests.Clear();
            _commands.Clear();
        }
    }

    /// <summary>Se reinicia solo, como al quedarse un instante sin corriente: pierde lo que se le había dicho.</summary>
    public void Restart()
    {
        lock (_lock)
        {
            Reset();
            Say("\r\rELM327 v1.4b\r\r>");
        }
    }

    /// <summary>Deja una línea a medias, como si otro programa se hubiera cerrado mientras escribía.</summary>
    public void LeaveHalfWritten(string line)
    {
        lock (_lock)
        {
            _line.Append(line);
        }
    }

    public IAdapterPort Open(int speed)
    {
        if (Unplugged)
        {
            throw new IOException("El adaptador simulado está desenchufado.");
        }

        OpenCount++;
        return new Port(this, speed == Speed);
    }

    private sealed class Port(SimulatedAdapter adapter, bool rightSpeed) : IAdapterPort
    {
        private bool _closed;

        public void Write(ReadOnlySpan<byte> data)
        {
            Check();
            if (rightSpeed)
            {
                adapter.Hear(data);
            }
        }

        public int Read(Span<byte> buffer, int timeoutMs)
        {
            var until = Stopwatch.GetTimestamp() + (timeoutMs * Stopwatch.Frequency / 1000);
            while (true)
            {
                Check();
                var count = rightSpeed ? adapter.Take(buffer) : 0;
                if (count > 0 || Stopwatch.GetTimestamp() >= until)
                {
                    return count;
                }

                Thread.Sleep(1);
            }
        }

        private void Check()
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (adapter.Unplugged)
            {
                throw new IOException("El adaptador ya no está en el USB.");
            }
        }

        public void Dispose() => _closed = true;
    }

    private int Take(Span<byte> buffer)
    {
        lock (_lock)
        {
            Arrive();
            var count = Math.Min(buffer.Length, _output.Length);
            for (var i = 0; i < count; i++)
            {
                buffer[i] = (byte)_output[i];
            }

            _output.Remove(0, count);
            return count;
        }
    }

    /// <summary>Saca lo que ya debería haber dicho, en su orden.</summary>
    private void Arrive()
    {
        var now = Stopwatch.GetTimestamp();
        foreach (var due in _pending.Where(p => p.At <= now).OrderBy(p => p.At).ToList())
        {
            _output.Append(due.Text);
            _pending.Remove(due);
        }
    }

    private void Hear(ReadOnlySpan<byte> data)
    {
        lock (_lock)
        {
            foreach (var b in data)
            {
                Arrive();
                var letter = Mishears?.Invoke((char)b) ?? (char)b;
                if (_pending.Exists(p => p.Ready))
                {
                    // Estaba ocupado: se para, y lo que fuera a llegar se pierde.
                    _pending.Clear();
                    Say("STOPPED\r\r>");
                    if (KeepsInterruption && letter != '\r')
                    {
                        _line.Append(letter);
                    }

                    continue;
                }

                Say(letter.ToString());
                if (letter != '\r')
                {
                    _line.Append(letter);
                    continue;
                }

                var line = _line.Replace(" ", "").ToString().ToUpperInvariant();
                _line.Clear();
                LineHeard?.Invoke(line);
                if (line.Length == 0)
                {
                    Repeated += CarriageReturnRepeats;
                    line = _last;
                }

                _last = line;
                Run(line);
            }
        }
    }

    private void Say(string text) => _output.Append(text);

    private void Later(TimeSpan delay, string text, bool ready) =>
        _pending.Add((Stopwatch.GetTimestamp() + (long)(delay.TotalSeconds * Stopwatch.Frequency), text, ready));

    private void Reset()
    {
        _pending.Clear();
        _line.Clear();
        _headers = false;
        _spaces = true;
        _can = false;
        _formatting = true;
        _flowControl = true;
        _header = 0x7DF;
        _filter = null;
        _flowHeader = 0;
        _flowData = "";
        _flowMode = 0;
    }

    private void Run(string line)
    {
        if (line.StartsWith("AT", StringComparison.Ordinal) || line.StartsWith("ST", StringComparison.Ordinal))
        {
            _commands.Add(line);
            var answer = Missing.Any(m => line.StartsWith(m, StringComparison.Ordinal)) ? "?" : Obey(line);
            Say($"{answer}\r\r>");
        }
        else if (line.Length is > 0 and <= 14 && line.Length % 2 == 0 && line.All(char.IsAsciiHexDigit))
        {
            Ask(Convert.FromHexString(line));
        }
        else
        {
            Say("?\r\r>");
        }
    }

    private string Obey(string command)
    {
        static int Hex(string text) => int.Parse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

        switch (command)
        {
            case "ATZ":
                Reset();
                return "\r\rELM327 v1.4b";
            case "ATRV":
                return InCar ? "12.6V" : "0.0V";
            case "STI":
                return Device is null ? "?" : Firmware;
            case "STDI":
                return Device ?? "?";
            case "STSN":
                return Serial ?? "?";
            case "ATH0" or "ATH1":
                _headers = command[^1] == '1';
                return "OK";
            case "ATS0" or "ATS1":
                _spaces = command[^1] == '1';
                return "OK";
            case "ATCAF0" or "ATCAF1":
                _formatting = command[^1] == '1';
                return "OK";
            case "ATCFC0" or "ATCFC1":
                _flowControl = command[^1] == '1';
                return "OK";
            case "ATSP6":
                _can = true;
                return "OK";
            case "ATL0" or "ATAT0" or "ATAT1" or "ATAT2":
                return "OK";
        }

        if (command.Length == 7 && command.StartsWith("ATSH", StringComparison.Ordinal))
        {
            _header = Hex(command[4..]);
        }
        else if (command.Length == 8 && command.StartsWith("ATCRA", StringComparison.Ordinal))
        {
            _filter = Hex(command[5..]);
        }
        else if (command.Length == 9 && command.StartsWith("ATFCSH", StringComparison.Ordinal))
        {
            _flowHeader = Hex(command[6..]);
        }
        else if (command.Length == 12 && command.StartsWith("ATFCSD", StringComparison.Ordinal))
        {
            _flowData = command[6..];
        }
        else if (command is "ATFCSM0" or "ATFCSM1")
        {
            // Sin haberle dicho antes qué enviar y a quién, no lo admite.
            if (command[^1] == '1' && (_flowHeader == 0 || _flowData.Length == 0))
            {
                return "?";
            }

            _flowMode = command[^1] - '0';
        }
        else if (!(command.Length == 6 && command.StartsWith("ATST", StringComparison.Ordinal)))
        {
            return "?";
        }

        return "OK";
    }

    private void Ask(byte[] request)
    {
        if (!_can)
        {
            Searched = true;
            Later(Listens, "SEARCHING...\rUNABLE TO CONNECT\r\r>", ready: true);
            return;
        }

        if (!InCar || Deaf)
        {
            Later(TimeSpan.FromMilliseconds(20), "CAN ERROR\r\r>", ready: true);
            return;
        }

        var module = Car.Model.Modules.FirstOrDefault(m => m.CanId == _header);
        if (module is null)
        {
            Later(Listens, "NO DATA\r\r>", ready: true);
            return;
        }

        _requests.Add(new SimulatedRequest(module.Address, request, _clock.Elapsed));
        var ecu = IgnitionOn ? Car.Ecus.FirstOrDefault(e => e.Address == module.Address) : null;
        var behaviour = ecu is null ? Misbehaviour.Silent : Behaviour?.Invoke(module.Address, request) ?? Misbehaviour.None;
        var answer = behaviour switch
        {
            Misbehaviour.Silent => null,
            Misbehaviour.ConditionsNotCorrect => [0x7F, request[0], 0x22],
            Misbehaviour.ServiceNotSupported => [0x7F, request[0], 0x11],
            _ => ecu!.Respond(request),
        };
        if (answer is null || (_filter is { } filter && filter != module.AnswerCanId))
        {
            Later(Listens, "NO DATA\r\r>", ready: true);
            return;
        }

        var at = ResponseDelay;
        if (behaviour == Misbehaviour.Pending)
        {
            Later(at, Line(module.AnswerCanId!.Value, [0x03, 0x7F, request[0], 0x78]), ready: false);
            at += PendingDelay;
        }

        var complete = _flowControl && (_flowMode == 0 ? _header is >= 0x7E0 and <= 0x7E7
            : _flowHeader == _header && _flowData.StartsWith("30", StringComparison.Ordinal));
        IReadOnlyList<string> lines = [.. Frames(answer).Take(complete ? int.MaxValue : 1).Select(f => Line(module.AnswerCanId!.Value, f))];
        lines = behaviour switch
        {
            Misbehaviour.BadChecksum => [.. lines.Select(l => l.TrimEnd('\r') + " <DATA ERROR\r")],
            Misbehaviour.Truncated => [.. lines.Take(Math.Max(1, lines.Count - 1)).Select(l => lines.Count > 1 ? l : l[..8] + "\r")],
            _ => Script?.Invoke(module.Address, request, lines) ?? lines,
        };
        foreach (var line in lines)
        {
            Later(at, line, ready: false);
        }

        Later(at + Listens, "\r>", ready: true);
    }

    private static IEnumerable<byte[]> Frames(byte[] answer)
    {
        if (answer.Length <= 7)
        {
            yield return [(byte)answer.Length, .. answer];
            yield break;
        }

        yield return [(byte)(0x10 | (answer.Length >> 8)), (byte)answer.Length, .. answer.AsSpan(0, 6)];
        var turn = 1;
        for (var sent = 6; sent < answer.Length; sent += 7)
        {
            yield return [(byte)(0x20 | (turn++ & 0x0F)), .. answer.AsSpan(sent, Math.Min(7, answer.Length - sent))];
        }
    }

    private string Line(ushort id, byte[] frame)
    {
        var data = _formatting && ShowsPadding ? [.. frame, .. Enumerable.Repeat((byte)0x55, 8 - frame.Length)] : frame;
        var parts = data.Select(b => b.ToString("X2", CultureInfo.InvariantCulture));
        var shown = _headers ? parts.Prepend(id.ToString("X3", CultureInfo.InvariantCulture)) : parts;
        return string.Join(_spaces ? " " : "", shown) + "\r";
    }
}
