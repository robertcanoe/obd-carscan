using System.IO.Ports;
using System.Reflection;
using System.Text;
using EdiabasLib;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>
/// El puerto del sistema, con el motor y el puerto serie de verdad: lo que <see cref="SystemPortInterface"/> corrige. Al
/// desenchufar el cable, .NET deja de atender el puerto, y el segundo envío y el cierre esperaban para siempre. Con el ordenador
/// ocupado, se perdían respuestas que habían llegado bien.
/// </summary>
public sealed class SystemPortTests
{
    private static readonly byte[] Telegram = [0x82, 0x12, 0xF1, 0x1A, 0x80, 0x1F];
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(6);

    static SystemPortTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Fact]
    public void Tras_desenchufarlo_ni_enviar_ni_cerrar_se_quedan_esperando()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var terminal = new PseudoTerminal();
        var (ediabas, port) = Open(terminal.Port);
        Assert.True(Send(port));
        Assert.Equal(Telegram, terminal.Receive(Telegram.Length));

        terminal.HangUp();

        Assert.False(InTime(() => Send(port)));
        Assert.False(InTime(() => Send(port)));
        Assert.False(InTime(() => Send(port)));
        Assert.True(InTime(port.InterfaceDisconnect));
        ediabas.Dispose();
    }

    /// <summary>El otro momento malo: con bytes del cable todavía sin leer.</summary>
    [Fact]
    public void Tambien_si_se_desenchufa_mientras_llegaba_la_respuesta()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var terminal = new PseudoTerminal();
        var (ediabas, port) = Open(terminal.Port);
        Assert.True(Send(port));
        terminal.Send(Telegram);
        terminal.HangUp();

        InTime(() => Receive(port, new byte[Telegram.Length], 200));
        Assert.False(InTime(() => Send(port)));
        Assert.False(InTime(() => Send(port)));
        Assert.True(InTime(port.InterfaceDisconnect));
        ediabas.Dispose();
    }

    [Fact]
    public void Despues_se_puede_abrir_otra_vez()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        for (var i = 0; i < 3; i++)
        {
            using var terminal = new PseudoTerminal();
            var (ediabas, port) = Open(terminal.Port);
            Assert.True(InTime(() => Send(port)));
            Assert.Equal(Telegram, terminal.Receive(Telegram.Length));
            terminal.HangUp();
            Assert.False(InTime(() => Send(port)));
            Assert.False(InTime(() => Send(port)));
            Assert.True(InTime(port.InterfaceDisconnect));
            ediabas.Dispose();
        }
    }

    /// <summary>
    /// Que se pierda una respuesta es cuestión de suerte (una de cada 400, con el ordenador a tope): lo que asegura que no pase es
    /// el límite, y es lo que se comprueba primero.
    /// </summary>
    [Fact]
    public void Con_el_ordenador_ocupado_se_leen_enteras_todas_las_respuestas()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var terminal = new PseudoTerminal();
        var (ediabas, port) = Open(terminal.Port);
        Assert.Equal(SystemPortInterface.PatienceMs, SystemPort.ReadTimeout);
        Assert.Equal(SystemPortInterface.PatienceMs, SystemPort.WriteTimeout);

        using (new BusyComputer())
        {
            for (var i = 0; i < 150; i++)
            {
                var answer = Enumerable.Range(i, 40).Select(n => (byte)n).ToArray();
                terminal.Send(answer);
                byte[] read = [.. Read(port, 4), .. Read(port, 36)];
                Assert.Equal(answer, read);
            }
        }

        Assert.True(port.InterfaceDisconnect());
        ediabas.Dispose();
    }

    /// <summary>Una respuesta larga llega a trozos: el motor espera al siguiente en lugar de quedarse con lo que hay.</summary>
    [Fact]
    public void Una_respuesta_que_llega_a_trozos_se_lee_entera()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var terminal = new PseudoTerminal();
        var (ediabas, port) = Open(terminal.Port);
        var answer = Enumerable.Range(0, 250).Select(n => (byte)n).ToArray();
        var sending = new Thread(() =>
        {
            foreach (var piece in answer.Chunk(62))
            {
                terminal.Send(piece);
                Thread.Sleep(5);
            }
        });
        sending.Start();

        Assert.Equal(answer, Read(port, answer.Length));

        sending.Join();
        Assert.True(port.InterfaceDisconnect());
        ediabas.Dispose();
    }

    /// <summary>Con el cable en su sitio, cerrar no se come lo último que se envió y deja el puerto libre para otros.</summary>
    [Fact]
    public void Cerrar_con_normalidad_suelta_el_puerto()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        using var terminal = new PseudoTerminal();
        var (ediabas, port) = Open(terminal.Port);
        Assert.True(Send(port));
        Assert.True(InTime(port.InterfaceDisconnect));
        ediabas.Dispose();

        Assert.Equal(Telegram, terminal.Receive(Telegram.Length));
        using var other = terminal.TakeExclusively();
    }

    /// <summary>Más hilos trabajando que procesadores, hasta que se suelta.</summary>
    private sealed class BusyComputer : IDisposable
    {
        private readonly List<Thread> _threads = [];
        private volatile bool _done;

        public BusyComputer()
        {
            for (var i = 0; i < Environment.ProcessorCount * 2; i++)
            {
                var thread = new Thread(() =>
                {
                    while (!_done)
                    {
                    }
                }) { IsBackground = true };
                thread.Start();
                _threads.Add(thread);
            }
        }

        public void Dispose()
        {
            _done = true;
            _threads.ForEach(t => t.Join());
        }
    }

    private static (EdiabasNet Ediabas, SystemPortInterface Port) Open(string name)
    {
        var ediabas = new EdiabasNet();
        var port = new SystemPortInterface();
        ediabas.EdInterfaceClass = port;
        port.ComPort = name;
        Assert.True(port.InterfaceConnect());
        return (ediabas, port);
    }

    private static bool Send(EdInterfaceObd port) => (bool)Method("SendData", typeof(byte[]), typeof(int), typeof(bool))
        .Invoke(port, [Telegram, Telegram.Length, false])!;

    private static bool Receive(EdInterfaceObd port, byte[] buffer, int timeoutMs) =>
        (bool)Method("ReceiveData", typeof(byte[]), typeof(int), typeof(int), typeof(int), typeof(int), typeof(bool))
            .Invoke(port, [buffer, 0, buffer.Length, timeoutMs, timeoutMs, false])!;

    private static byte[] Read(EdInterfaceObd port, int length)
    {
        var buffer = new byte[length];
        Assert.True(Receive(port, buffer, 1000), "Se ha perdido una respuesta que había llegado bien.");
        return buffer;
    }

    /// <summary>El puerto que EdiabasLib guarda para todo el proceso.</summary>
    private static SerialPort SystemPort => (SerialPort)typeof(EdInterfaceObd)
        .GetField("SerialPort", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

    private static MethodInfo Method(string name, params Type[] parameters) =>
        typeof(EdInterfaceObd).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic, parameters)!;

    /// <summary>En otro hilo: si no vuelve, la prueba falla en vez de quedarse esperando también.</summary>
    private static bool InTime(Func<bool> step)
    {
        var result = false;
        var thread = new Thread(() => result = step()) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(Limit), "Se ha quedado esperando a un cable que ya no está.");
        return result;
    }
}
