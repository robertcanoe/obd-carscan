using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using ObdCarScan.CableBridge;
using ObdCarScan.Diagnostics.Vehicle;

// obd-carscan-cable-bridge SOCKET REGISTRO [latencia_ms] [e90|f31|rapid]
//
// Al conectar con el socket, QEMU enchufa el «cable» al USB de la máquina virtual; al terminar, lo desenchufa. Detrás hay un cable
// K+DCAN en un BMW inventado o, con «rapid», un adaptador OBD en el Škoda. Las órdenes llegan por la entrada, una por línea:
//   contacto     el coche contesta (así empieza)
//   motor        además, con el motor en marcha
//   callado      contacto quitado: hay eco, pero no contesta nadie
//   suelto       no está en la toma del coche: no tiene corriente, y un cable no devuelve ni el eco
//   perder       lo próximo que se envíe se estropea: el telegrama no llega al coche, o el adaptador oye otra letra
//   desenchufar  fin
// En el registro queda todo lo que ha salido del ordenador, para comprobar que solo son lecturas.
if (args.Length < 2)
{
    Console.Error.WriteLine("Uso: obd-carscan-cable-bridge SOCKET REGISTRO [latencia_ms] [e90|f31|rapid]");
    return 2;
}

var latency = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 0;
var model = args.Length > 3 ? CarModel.Find(args[3]) ?? throw new ArgumentException($"No se conoce el coche «{args[3]}».") : CarModel.E90;
var clock = Stopwatch.StartNew();
var gate = new Lock();
using var log = new StreamWriter(args[1]) { AutoFlush = true };
IPlug plug = model.Cable == CableKind.Obd ? new AdapterPlug(model, Note) : new CablePlug(model, Note);
using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
socket.Connect(new UnixDomainSocketEndPoint(args[0]));

void Note(string text)
{
    lock (gate)
    {
        log.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{clock.Elapsed.TotalSeconds,9:F3} {text}"));
    }
}

using var stop = new CancellationTokenSource();
new Thread(ReadOrders) { IsBackground = true }.Start();
var toComputer = new Thread(SendToComputer) { IsBackground = true };
toComputer.Start();
Note("ENCHUFADO");
Console.WriteLine("enchufado");
ReceiveFromComputer();
Note("DESENCHUFADO");
stop.Cancel();
toComputer.Join(TimeSpan.FromSeconds(2));
return 0;

void ReadOrders()
{
    while (Console.ReadLine() is { } order && order != "desenchufar")
    {
        plug.Obey(order);
        Note("ORDEN " + order);
        Console.WriteLine(order);
    }

    // Cerrar el socket despierta a quien esté esperando en él.
    stop.Cancel();
    socket.Shutdown(SocketShutdown.Both);
}

// Lo que va hacia el ordenador, a trozos como los del chip: 62 bytes, o los que haya cuando vence su temporizador.
void SendToComputer()
{
    var batch = new List<byte>();
    var since = Stopwatch.StartNew();
    while (!stop.IsCancellationRequested)
    {
        while (plug.Next() is { } one)
        {
            if (batch.Count == 0)
            {
                since.Restart();
            }

            batch.Add(one);
        }

        if (batch.Count < 62 && (batch.Count == 0 || since.ElapsedMilliseconds < latency))
        {
            Thread.Sleep(1);
            continue;
        }

        var chunk = batch.Take(62).ToArray();
        batch.RemoveRange(0, chunk.Length);
        since.Restart();
        try
        {
            socket.Send(chunk);
        }
        catch (SocketException)
        {
            return;
        }
    }
}

void ReceiveFromComputer()
{
    var buffer = new byte[4096];
    while (!stop.IsCancellationRequested)
    {
        if (!socket.Poll(20_000, SelectMode.SelectRead))
        {
            plug.Idle();
            continue;
        }

        int received;
        try
        {
            received = socket.Receive(buffer);
        }
        catch (SocketException)
        {
            return;
        }

        if (received == 0)
        {
            return;
        }

        plug.Write(buffer.AsSpan(0, received));
    }
}
