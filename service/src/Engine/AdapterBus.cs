using System.Diagnostics;
using System.Globalization;
using System.Text;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Engine;

/// <summary>El puerto se abre, pero lo que hay en él no sirve como adaptador OBD.</summary>
public sealed class NotAnAdapterException(string message, Exception? inner = null) : BusOpenException(message, inner);

/// <summary>Lo que un adaptador dice de sí mismo.</summary>
/// <param name="Firmware">«STN2232 v5.12.4» en un OBDLink; «ELM327 v1.5» en los demás.</param>
/// <param name="Device">Modelo y revisión, como «OBDLink EX r2.7.1». Solo lo dicen los OBDLink.</param>
/// <param name="Serial">Número de serie. Solo lo dicen los OBDLink.</param>
public sealed record AdapterIdentity(string Firmware, string? Device, string? Serial);

/// <summary>
/// <see cref="IEcuBus"/> sobre un adaptador OBD con órdenes de texto: un OBDLink, para el que está hecho, o un ELM327 que admita las
/// mismas. Él se encarga de la red CAN, y aquí se juntan las tramas de las respuestas. No es seguro entre hilos: lo usa un solo
/// trabajador.
/// </summary>
/// <remarks>
/// <para>
/// Por aquí solo salen las lecturas que admite <see cref="WriteLock.CheckObd"/> y las órdenes escritas en este fichero, y ninguna
/// cambia nada en el coche. El adaptador devuelve cada letra según la recibe y no hace nada hasta el retorno de carro: antes de
/// mandárselo se comprueba que ha oído exactamente lo que se le ha escrito. Así, un bit cambiado por el camino no puede convertir una
/// lectura en otra cosa.
/// </para>
/// <para>
/// Un retorno de carro suelto repite la última petición: no se envía nunca.
/// </para>
/// </remarks>
public sealed class AdapterBus : IEcuBus
{
    private const string Prompt = ">";

    /// <summary>
    /// Una línea que no es ni una orden ni una petición: el adaptador la rechaza. Sirve para cerrar sin riesgo una a medias, y para
    /// interrumpir lo que esté haciendo.
    /// </summary>
    private const string Refused = "XX\r";

    private const string NoAnswer =
        "Lo que hay en el USB no contesta como un adaptador OBD. El cable K+DCAN de los BMW no sirve para este coche.";

    /// <summary>Lo que dice si en la red no hay nadie que dé por recibida una petición.</summary>
    public const string NobodyThere = "CAN ERROR";

    private const int EchoMs = 1000;
    /// <summary>A una orden contesta en unos milisegundos.</summary>
    private const int CommandMs = 700;

    /// <summary>Reiniciarse le lleva casi un segundo.</summary>
    private const int ResetMs = 3000;

    /// <summary>Cuánto callado quiere decir que ha terminado de contestar.</summary>
    private const int QuietMs = 120;

    /// <summary>Lo más que escucha sin que conteste nadie (<c>ATSTFF</c>), con margen: después lo dice él.</summary>
    private const int ListenMs = 2200;

    /// <summary>Lo que espera tras un «ocupada» la norma (P2*) y el propio adaptador, con margen.</summary>
    private const int BusyMs = 6200;

    /// <summary>Con menos que esto en la toma no es un coche: está solo en el USB.</summary>
    private const double NoCar = 6.0;

    /// <summary>A la que vienen de fábrica un OBDLink y, si no contesta, la mayoría de los ELM327.</summary>
    /// <remarks>Lo que oye a una velocidad que no es la suya no contiene ni cifras ni retornos de carro: no puede hacer nada con ello.</remarks>
    private static readonly int[] Speeds = [115_200, 38_400];

    private static readonly string[] Setup =
    [
        // Solo retornos de carro, los bytes separados y delante quién contesta.
        "ATL0", "ATS1", "ATH1",
        // Él pone la longitud de cada petición y pide las tramas que faltan de una respuesta larga.
        "ATCAF1", "ATCFC1",
        // CAN a 500 kbit/s con identificadores de 11 bits, sin buscar otro protocolo: al buscarlo manda peticiones por su cuenta.
        "ATSP6",
        // Espera hasta un segundo la primera respuesta y ajusta las siguientes a lo que tardan.
        "ATAT1", "ATSTFF",
    ];

    private readonly IAdapterPort _port;
    private readonly CarModel _model;
    private readonly byte[] _chunk = new byte[256];
    private readonly StringBuilder _input = new();

    private bool _ready;
    private ushort? _target;
    private bool _flowControl;
    private bool _disposed;

    private AdapterBus(IAdapterPort port, CarModel model)
    {
        _port = port;
        _model = model;
    }

    public AdapterIdentity Identity { get; private set; } = new("", null, null);

    public bool IsOpen => !_disposed;

    /// <summary>Abre un puerto serie del sistema.</summary>
    /// <param name="model">El coche: de él salen los identificadores CAN de sus centralitas.</param>
    /// <exception cref="NotAnAdapterException">Lo que hay en el puerto no contesta como un adaptador OBD.</exception>
    public static AdapterBus OpenSerial(string port, CarModel model) =>
        Open(speed => new SystemAdapterPort(port, speed), model);

    /// <summary>Usa un puerto que no es del sistema.</summary>
    /// <param name="open">Lo abre a una velocidad.</param>
    public static AdapterBus OpenVirtual(Func<int, IAdapterPort> open, CarModel model) => Open(open, model);

    private static AdapterBus Open(Func<int, IAdapterPort> open, CarModel model)
    {
        AdapterException? last = null;
        foreach (var speed in Speeds)
        {
            IAdapterPort? port = null;
            try
            {
                port = open(speed);
                var bus = new AdapterBus(port, model);
                bus.Initialize();
                return bus;
            }
            catch (AdapterException e)
            {
                port!.Dispose();
                last = e;
                if (e.Understood)
                {
                    break;
                }
            }
            catch (Exception e) when (IsPortFailure(e))
            {
                port?.Dispose();
                throw new BusOpenException(e.Message, e);
            }
        }

        throw new NotAnAdapterException(last!.Message, last);
    }

    private static bool IsPortFailure(Exception e) =>
        e is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException or ArgumentException;

    /// <summary>El adaptador no hace lo que hace falta.</summary>
    /// <param name="understood">Ha contestado como un ELM327: no es cosa de la velocidad.</param>
    private sealed class AdapterException(string message, bool understood) : IOException(message)
    {
        public bool Understood { get; } = understood;
    }

    /// <exception cref="WriteBlockedException">No es una lectura permitida: no se envía.</exception>
    public Exchange Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        WriteLock.CheckObd(request);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_model.Module(address) is not { CanId: { } to, AnswerCanId: { } from })
        {
            throw new WriteBlockedException("No es una centralita de este coche.");
        }

        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        var copy = request.ToArray();
        var resent = false;
        Outcome outcome;
        try
        {
            outcome = Ask(to, from, copy, options, ref resent);
            if (options.Retry && outcome.Status is ExchangeStatus.NoResponse or ExchangeStatus.CommError)
            {
                outcome = Ask(to, from, copy, options, ref resent);
            }
        }
        catch (Exception e) when (IsPortFailure(e))
        {
            _ready = false;
            outcome = new Outcome(ExchangeStatus.CableError, Error: e.Message);
        }

        return new Exchange
        {
            Address = address,
            Request = copy,
            Response = outcome.Data,
            Status = outcome.Status,
            NegativeResponseCode = outcome is { Status: ExchangeStatus.Rejected, Data: [_, _, var code, ..] } ? code : null,
            StartedAt = started,
            Duration = watch.Elapsed,
            Error = outcome.Error,
            Resent = resent,
        };
    }

    /// <exception cref="WriteBlockedException">Siempre: en estos coches se pregunta a cada centralita por separado.</exception>
    public IReadOnlyList<Exchange> SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options) =>
        throw new WriteBlockedException("En este coche se pregunta a cada centralita por separado.");

    private readonly record struct Outcome(ExchangeStatus Status, byte[]? Data = null, string? Error = null);

    /// <param name="resent">El adaptador no había oído bien la petición y se le ha vuelto a escribir.</param>
    private Outcome Ask(ushort to, ushort from, byte[] request, ExchangeOptions options, ref bool resent)
    {
        // Callado entre dos líneas: si dice algo, es que se ha reiniciado y ha perdido lo que se le había dicho.
        if (Next(0) is not null || !_ready)
        {
            Initialize();
        }

        Aim(to, from);
        var line = Convert.ToHexString(request);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!Type(line))
            {
                resent = true;
                continue;
            }

            if (Listen(from, request, options) is { } outcome)
            {
                return outcome;
            }
        }

        throw new AdapterException("El adaptador no oye bien lo que se le escribe.", understood: false);
    }

    /// <summary>Espera la respuesta a lo que se acaba de escribir.</summary>
    /// <returns>Null si el adaptador no ha entendido la línea: no ha mandado nada.</returns>
    private Outcome? Listen(ushort from, byte[] request, ExchangeOptions options)
    {
        var watch = Stopwatch.StartNew();
        var reader = new IsoTpReader();
        var busy = false;
        var foreign = false;
        string? trouble = null;
        var deaf = false;
        while (Next(busy ? BusyMs : ListenMs) is { } line)
        {
            if (line == Prompt)
            {
                // Ya no escucha: lo que haya es lo que hay.
                return trouble is not null || reader.Incomplete
                        ? new Outcome(busy ? ExchangeStatus.StillBusy : ExchangeStatus.CommError, Error: trouble ?? "Respuesta cortada")
                    : busy ? new Outcome(ExchangeStatus.StillBusy, Error: "Pidió tiempo y no contestó")
                    : foreign ? new Outcome(ExchangeStatus.CommError, Error: "Contestan a otra cosa")
                    : deaf ? Deaf()
                    : new Outcome(ExchangeStatus.NoResponse, Error: "NO DATA");
            }

            if (TryFrame(line, out var id, out var bytes, out var damaged))
            {
                if (id != from)
                {
                    foreign = true;
                    continue;
                }

                byte[]? message = null;
                try
                {
                    message = damaged ? null : reader.Add(bytes);
                    trouble ??= damaged ? "Trama dañada" : null;
                }
                catch (InvalidDataException e)
                {
                    trouble ??= e.Message;
                }

                if (message is [0x7F, var service, var code, ..] && service == request[0])
                {
                    if (code == 0x78)
                    {
                        busy = true;
                    }
                    else
                    {
                        StopListening();
                        return new Outcome(ExchangeStatus.Rejected, message);
                    }
                }
                else if (message is not null && Answers.IsAnswerTo(request, message))
                {
                    StopListening();
                    return new Outcome(ExchangeStatus.Ok, message);
                }
                else if (message is not null)
                {
                    foreign = true;
                }
            }
            else if (line == "?")
            {
                Answer(CommandMs);
                return null;
            }
            else if (line is NobodyThere or "BUS ERROR")
            {
                deaf = true;
            }
            else if (line != "NO DATA")
            {
                trouble ??= line;
                // «BUFFER FULL» estropea esta respuesta. Lo demás quiere decir que se ha reiniciado o que no está como se le dejó.
                _ready &= line is "BUFFER FULL" or "STOPPED";
            }

            if (watch.ElapsedMilliseconds > options.PatienceMs)
            {
                StopListening();
                return new Outcome(busy ? ExchangeStatus.StillBusy : ExchangeStatus.CommError, Error: "Se agotó la espera");
            }
        }

        // Ni contesta ni dice que haya terminado: o se ha perdido el retorno de carro o ya no está. Al prepararlo otra vez se sabrá.
        _ready = false;
        return new Outcome(ExchangeStatus.CommError, Error: "El adaptador se ha quedado a medias");
    }

    /// <summary>
    /// Nadie en la red ha dado por recibida la petición. Con el adaptador solo en el USB es lo normal; dentro del coche, la red duerme o
    /// el adaptador no llega a ella.
    /// </summary>
    private Outcome Deaf() => Voltage() is { } volts && volts < NoCar
        ? new Outcome(ExchangeStatus.CableError,
            Error: string.Create(CultureInfo.InvariantCulture, $"{NobodyThere}, {volts:0.0} V en la toma"))
        : new Outcome(ExchangeStatus.NoResponse, Error: NobodyThere);

    /// <summary>La tensión de la toma del coche, o null si el adaptador no la da.</summary>
    private double? Voltage() => Command("ATRV") is [var text, ..]
        && double.TryParse(text.TrimEnd('V', 'v', ' '), NumberStyles.Float, CultureInfo.InvariantCulture, out var volts) ? volts : null;

    /// <summary>
    /// Con la respuesta entera ya no hay nada que escuchar. Sin esto seguiría un rato más, por si hubiera otra, y cada lectura tardaría
    /// hasta un segundo.
    /// </summary>
    private void StopListening()
    {
        if (Next(0) == Prompt)
        {
            return;
        }

        Put("X");
        var stopped = false;
        while (Next(CommandMs) is { } line)
        {
            if (line != Prompt)
            {
                stopped |= line == "STOPPED";
                continue;
            }

            if (!stopped)
            {
                // Había terminado justo antes: esa X empieza una línea nueva. Con otra detrás, la rechaza.
                Put(Refused[1..]);
                Answer(CommandMs);
            }

            return;
        }

        _ready = false;
    }

    /// <summary>Le dice a quién se pregunta y a quién hay que escuchar. Solo cambia al pasar a otra centralita.</summary>
    private void Aim(ushort to, ushort from)
    {
        if (_target == to)
        {
            return;
        }

        _target = null;
        Set($"ATSH{to:X3}");
        // Para que una centralita mande el resto de una respuesta larga, el permiso tiene que llegarle con el identificador suyo.
        Set($"ATFCSH{to:X3}");
        if (!_flowControl)
        {
            Set("ATFCSD300000");
            Set("ATFCSM1");
            _flowControl = true;
        }

        Set($"ATCRA{from:X3}");
        _target = to;
    }

    private void Initialize()
    {
        _ready = false;
        _flowControl = false;
        _target = null;
        _input.Clear();
        // Otro programa pudo dejarlo escuchando o con una línea a medias.
        Put(Refused);
        var silent = true;
        while (Next(silent ? EchoMs : QuietMs) is not null)
        {
            silent = false;
        }

        if (silent)
        {
            throw new AdapterException(NoAnswer, understood: false);
        }

        _input.Clear();
        Put("ATZ\r");
        if (Answer(ResetMs)?.Find(l => l.Contains("ELM327", StringComparison.Ordinal)) is not { } banner)
        {
            throw new AdapterException(NoAnswer, understood: false);
        }

        foreach (var command in Setup)
        {
            Set(command);
        }

        Identity = new AdapterIdentity(
            Says("STI") ?? banner[banner.IndexOf("ELM327", StringComparison.Ordinal)..], Says("STDI"), Says("STSN"));
        _ready = true;
    }

    private void Set(string command)
    {
        if (Command(command) is not ["OK"])
        {
            throw new AdapterException(
                $"El adaptador no acepta una orden que hace falta ({command}). Se ha probado con las de un OBDLink.", understood: true);
        }
    }

    /// <summary>Lo que contesta a una orden que no todos tienen.</summary>
    private string? Says(string command) => Command(command) is [not "?" and var answer, ..] ? answer : null;

    /// <summary>Da una orden al adaptador. No llega nada al coche.</summary>
    /// <returns>Las líneas con las que contesta.</returns>
    private List<string> Command(string command)
    {
        List<string>? answer = null;
        // Si rechaza una que sí entiende, es que tenía delante una letra suelta: a la segunda ya está limpio.
        for (var attempt = 0; attempt < 2 && answer is null or ["?"]; attempt++)
        {
            if (!Type(command))
            {
                continue;
            }

            answer = Answer(CommandMs);
            if (answer is null)
            {
                // No le ha llegado el retorno de carro, y guarda la línea: se cierra para que la rechace.
                Put(Refused);
                Answer(CommandMs);
            }
        }

        return answer ?? throw new AdapterException("El adaptador no oye bien lo que se le escribe.", understood: false);
    }

    /// <summary>
    /// Escribe una línea y, solo si el adaptador la ha oído igual, le da paso. Si no, la cierra de forma que la rechace.
    /// </summary>
    private bool Type(string line)
    {
        _input.Clear();
        Put(line);
        if (Heard(line))
        {
            Put("\r");
            return true;
        }

        Put(Refused);
        Answer(CommandMs);
        return false;
    }

    private bool Heard(string line)
    {
        var until = Stopwatch.GetTimestamp() + Ticks(EchoMs);
        while (_input.Length < line.Length)
        {
            if (!Receive(Left(until)))
            {
                return false;
            }
        }

        var echo = _input.ToString();
        _input.Clear();
        return echo == line;
    }

    /// <returns>Las líneas que dice hasta que vuelve a estar listo, o null si no llega a estarlo.</returns>
    private List<string>? Answer(int timeoutMs)
    {
        var lines = new List<string>();
        while (Next(timeoutMs) is { } line)
        {
            if (line == Prompt)
            {
                return lines;
            }

            lines.Add(line);
        }

        return null;
    }

    /// <summary>La siguiente línea, o la señal de que está listo para otra.</summary>
    /// <returns>Null si no llega en ese tiempo.</returns>
    private string? Next(int timeoutMs)
    {
        var until = Stopwatch.GetTimestamp() + Ticks(timeoutMs);
        while (true)
        {
            for (var i = 0; i < _input.Length; i++)
            {
                var end = _input[i] is '\r' or '\n';
                if (!end && _input[i] != Prompt[0])
                {
                    continue;
                }

                var line = _input.ToString(0, i).Trim();
                if (line.Length == 0 && !end)
                {
                    _input.Remove(0, i + 1);
                    return Prompt;
                }

                // La señal no cierra una línea: se queda para la próxima vez.
                _input.Remove(0, end ? i + 1 : i);
                if (line.Length > 0)
                {
                    return line;
                }

                i = -1;
            }

            if (!Receive(Left(until)))
            {
                return null;
            }
        }
    }

    private bool Receive(int timeoutMs)
    {
        var count = _port.Read(_chunk, timeoutMs);
        foreach (var b in _chunk.AsSpan(0, count))
        {
            // Algunos intercalan ceros.
            if (b != 0)
            {
                _input.Append((char)b);
            }
        }

        return count > 0;
    }

    private void Put(string text) => _port.Write(Encoding.ASCII.GetBytes(text));

    private static long Ticks(int milliseconds) => milliseconds * Stopwatch.Frequency / 1000;

    private static int Left(long until) =>
        (int)Math.Max(0, (until - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency);

    /// <summary>Una trama como la escribe el adaptador: «7E8 04 41 0C 11 32».</summary>
    /// <param name="damaged">Él mismo dice que no le ha llegado bien.</param>
    private static bool TryFrame(string line, out int id, out byte[] bytes, out bool damaged)
    {
        id = 0;
        bytes = [];
        var mark = line.IndexOf('<', StringComparison.Ordinal);
        damaged = mark >= 0;
        var parts = (damaged ? line[..mark] : line).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 2 or > 9 || parts[0].Length != 3
            || !int.TryParse(parts[0], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out id))
        {
            return false;
        }

        bytes = new byte[parts.Length - 1];
        for (var i = 1; i < parts.Length; i++)
        {
            if (parts[i].Length != 2
                || !byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i - 1]))
            {
                return false;
            }
        }

        return true;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _port.Dispose();
        }
    }
}
