using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using ObdCarScan.CableSimulator;
using ObdCarScan.DemoData;
using ObdCarScan.Diagnostics.Vehicle;

// obd-carscan-cable-bridge SOCKET REGISTRO [latencia_ms] [e90|f31]
//
// Al conectar con el socket, QEMU enchufa el «cable» al USB de la máquina virtual; al terminar, lo desenchufa. Las órdenes llegan
// por la entrada, una por línea:
//   contacto     el coche contesta (así empieza)
//   motor        además, con el motor en marcha
//   callado      contacto quitado: hay eco, pero no contesta nadie
//   suelto       el cable no está en la toma del coche: no tiene corriente y no devuelve ni el eco
//   perder       el próximo telegrama se pierde: ni llega al coche ni vuelve su eco
//   desenchufar  fin
// En el registro queda cada telegrama que ha salido del ordenador, para comprobar que solo son lecturas.
if (args.Length < 2)
{
    Console.Error.WriteLine("Uso: obd-carscan-cable-bridge SOCKET REGISTRO [latencia_ms] [e90|f31]");
    return 2;
}

var latency = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 0;
var model = args.Length > 3 ? CarModel.Find(args[3]) ?? throw new ArgumentException($"No se conoce el coche «{args[3]}».") : CarModel.E90;
var cable = new SimulatedCable(DemoProfile.CreateCar(model)) { ResponseDelay = TimeSpan.FromMilliseconds(4) };
using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
socket.Connect(new UnixDomainSocketEndPoint(args[0]));
cable.Open();
var clock = Stopwatch.StartNew();
var gate = new Lock();
using var log = new StreamWriter(args[1]) { AutoFlush = true };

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
        if (order == "perder")
        {
            cable.Losing = 1;
        }
        else
        {
            cable.NoVehicleSupply = order == "suelto";
            cable.IgnitionOn = order is "contacto" or "motor";
            cable.Car.EngineRunning = order == "motor";
        }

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
    var one = new byte[1];
    var batch = new List<byte>();
    var since = Stopwatch.StartNew();
    while (!stop.IsCancellationRequested)
    {
        while (cable.Read(one, 0, 0))
        {
            if (batch.Count == 0)
            {
                since.Restart();
            }

            batch.Add(one[0]);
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

// El microcontrolador del cable espera el telegrama entero antes de mandarlo al coche.
void ReceiveFromComputer()
{
    var buffer = new byte[4096];
    var pending = new List<byte>();
    var last = Stopwatch.StartNew();
    while (!stop.IsCancellationRequested)
    {
        if (!socket.Poll(20_000, SelectMode.SelectRead))
        {
            if (pending.Count > 0 && last.ElapsedMilliseconds > 500)
            {
                Note("SUELTO " + Convert.ToHexString([.. pending]));
                pending.Clear();
            }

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

        last.Restart();
        pending.AddRange(buffer.AsSpan(0, received));
        while (Length(pending) is { } length && pending.Count >= length)
        {
            var frame = pending.Take(length).ToArray();
            pending.RemoveRange(0, length);
            Note("PC " + Convert.ToHexString(frame));
            cable.Write(frame);
        }
    }
}

// BMW-FAST: la longitud va en los seis bits bajos del primer byte o, si son cero, en el cuarto.
static int? Length(List<byte> frame) =>
    frame.Count < 4 ? null
    : (frame[0] & 0x3F) is > 0 and var small ? small + 4
    : frame[3] + 5;
