using ObdCarScan.CableSimulator;
using ObdCarScan.Engine;

namespace ObdCarScan.Tests.Support;

/// <summary>Las operaciones de un puerto serie que pueden fallar.</summary>
public enum PortStep
{
    Configure,
    Write,
    Read,
    Discard,
}

/// <summary>Un puerto que funciona hasta que, en una llamada concreta, falla: de palabra o con la excepción que daría .NET.</summary>
internal sealed class FailingPort(SimulatedCable cable) : IVirtualSerialPort
{
    private readonly Dictionary<PortStep, int> _calls = [];

    public PortStep? Step { get; set; }

    /// <summary>En qué llamada, contando desde que se prepara el fallo, empieza a fallar.</summary>
    public int From { get; set; } = 1;

    /// <summary>Null para que la operación diga que no, sin excepción.</summary>
    public Func<Exception>? Error { get; set; }

    public int Failures { get; private set; }

    public void Prepare(PortStep step, int from, Func<Exception>? error)
    {
        _calls.Clear();
        (Step, From, Error) = (step, from, error);
    }

    public void Repair() => Step = null;

    private bool Fails(PortStep step)
    {
        var calls = _calls[step] = _calls.GetValueOrDefault(step) + 1;
        if (Step != step || calls < From)
        {
            return false;
        }

        Failures++;
        return Error is null ? true : throw Error();
    }

    public bool Open() => cable.Open();

    public void Close() => cable.Close();

    public bool Configure() => !Fails(PortStep.Configure) && cable.Configure();

    public void DiscardInput()
    {
        // Vaciar la entrada no dice si ha ido bien: solo puede fallar con una excepción.
        if (!Fails(PortStep.Discard))
        {
            cable.DiscardInput();
        }
    }

    public bool Write(ReadOnlySpan<byte> data) => !Fails(PortStep.Write) && cable.Write(data);

    public bool Read(Span<byte> buffer, int timeoutMs, int interByteTimeoutMs) =>
        !Fails(PortStep.Read) && cable.Read(buffer, timeoutMs, interByteTimeoutMs);
}
