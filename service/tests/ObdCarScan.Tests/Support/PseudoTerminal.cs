using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ObdCarScan.Tests.Support;

/// <summary>
/// Una pseudoterminal de Linux: para el programa es un puerto serie del sistema y la prueba tiene el otro extremo. Al colgar
/// (<see cref="HangUp"/>) el núcleo la deja en el mismo estado que a un USB serie desenchufado. En muchos núcleos no tiene líneas de
/// control (DTR, RTS): EdiabasLib no puede hacer con ella un intercambio completo, y el adaptador tiene que abrirse sin ellas.
/// </summary>
internal sealed class PseudoTerminal : IDisposable
{
    public const int ReadWriteNoControl = 0x2 | 0x100;
    private const nuint Exclusive = 0x540C;

    private int _master;

    public PseudoTerminal()
    {
        _master = posix_openpt(ReadWriteNoControl);
        Assert.True(_master >= 0 && grantpt(_master) == 0 && unlockpt(_master) == 0);
        Port = Marshal.PtrToStringUTF8(ptsname(_master))!;
    }

    public string Port { get; }

    /// <summary>Lo que ha escrito el programa; menos de lo pedido si no llega a tiempo.</summary>
    public byte[] Receive(int count)
    {
        var received = new List<byte>();
        var watch = Stopwatch.StartNew();
        var chunk = new byte[count];
        while (received.Count < count && watch.ElapsedMilliseconds < 3000)
        {
            var wait = new Poll { Descriptor = _master, Events = 1 };
            if (poll(ref wait, 1, 100) > 0 && read(_master, chunk, (nuint)(count - received.Count)) is > 0 and var some)
            {
                received.AddRange(chunk.AsSpan(0, (int)some));
            }
        }

        return [.. received];
    }

    /// <summary>Lo que haya escrito el programa hasta ahora, esperando como mucho ese tiempo.</summary>
    public byte[] Available(TimeSpan timeout)
    {
        var wait = new Poll { Descriptor = _master, Events = 1 };
        var chunk = new byte[256];
        return poll(ref wait, 1, (int)timeout.TotalMilliseconds) > 0 && (wait.Happened & 1) != 0
            && read(_master, chunk, (nuint)chunk.Length) is > 0 and var some ? chunk[..(int)some] : [];
    }

    public void Send(byte[] data) => Assert.Equal(data.Length, write(_master, data, (nuint)data.Length));

    /// <summary>Como desenchufar el cable.</summary>
    public void HangUp()
    {
        if (_master >= 0)
        {
            Assert.Equal(0, close(_master));
            _master = -1;
        }
    }

    public void Dispose() => HangUp();

    /// <summary>Otro programa abre el puerto en exclusiva, como hace .NET.</summary>
    /// <returns>Lo que hay que cerrar para soltarlo.</returns>
    public IDisposable TakeExclusively()
    {
        var other = open(Port, ReadWriteNoControl);
        Assert.Equal(0, ioctl(other, Exclusive));
        return new Closing(other);
    }

    private sealed class Closing(int descriptor) : IDisposable
    {
        public void Dispose() => Assert.Equal(0, close(descriptor));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Poll
    {
        public int Descriptor;
        public short Events;
        public short Happened;
    }

#pragma warning disable SYSLIB1054 // DllImport basta aquí.
    [DllImport("libc")]
    private static extern int posix_openpt(int flags);

    [DllImport("libc")]
    private static extern int grantpt(int descriptor);

    [DllImport("libc")]
    private static extern int unlockpt(int descriptor);

    [DllImport("libc")]
    private static extern IntPtr ptsname(int descriptor);

    [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int open(string path, int flags);

    [DllImport("libc")]
    private static extern int ioctl(int descriptor, nuint request);

    [DllImport("libc")]
    private static extern int poll(ref Poll what, nuint count, int timeoutMs);

    [DllImport("libc")]
    private static extern nint read(int descriptor, byte[] buffer, nuint count);

    [DllImport("libc")]
    private static extern nint write(int descriptor, byte[] buffer, nuint count);

    [DllImport("libc")]
    private static extern int close(int descriptor);
#pragma warning restore SYSLIB1054
}
