using System.Diagnostics;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>El adaptador por un puerto serie del sistema, con el de verdad de .NET: un pseudoterminal con el adaptador simulado detrás.</summary>
public sealed class SystemAdapterTests
{
    /// <summary>Lleva las letras del pseudoterminal al adaptador simulado y las suyas de vuelta.</summary>
    private sealed class Wire : IDisposable
    {
        private readonly Thread _thread;
        private volatile bool _stop;

        public Wire(PseudoTerminal terminal, SimulatedAdapter adapter)
        {
            _thread = new Thread(() =>
            {
                using var port = adapter.Open(115_200);
                var buffer = new byte[256];
                while (!_stop)
                {
                    if (terminal.Available(TimeSpan.Zero) is { Length: > 0 } typed)
                    {
                        port.Write(typed);
                    }

                    if (port.Read(buffer, 1) is > 0 and var count)
                    {
                        terminal.Send(buffer[..count]);
                    }
                }
            }) { IsBackground = true };
            _thread.Start();
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join();
        }
    }

    [Fact]
    public void Lee_por_un_puerto_del_sistema_y_si_se_desenchufa_no_se_queda_esperando()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var adapter = new SimulatedAdapter(SimulatedCar.CreateDemo(CarModel.Rapid)) { Listens = TimeSpan.FromMilliseconds(40) };
        using var terminal = new PseudoTerminal();
        using (new Wire(terminal, adapter))
        {
            using var bus = AdapterBus.OpenSerial(terminal.Port, CarModel.Rapid);
            Assert.Equal("OBDLink EX r2.7.1", bus.Identity.Device);
            for (var i = 0; i < 30; i++)
            {
                Assert.Equal(ExchangeStatus.Ok, bus.Send(0x01, ObdRequests.Vin, ExchangeOptions.Read).Status);
                Assert.Equal(ExchangeStatus.Ok, bus.Send(0x09, ObdRequests.ModuleFaults, ExchangeOptions.Read).Status);
            }

            Assert.Equal(ExchangeStatus.NoResponse, bus.Send(0x13, ObdRequests.PartNumber, ExchangeOptions.Unattended).Status);
        }

        // Otra vez, y ahora se desenchufa.
        var wire = new Wire(terminal, adapter);
        var open = AdapterBus.OpenSerial(terminal.Port, CarModel.Rapid);
        Assert.Equal(ExchangeStatus.Ok, open.Send(0x01, ObdRequests.Vin, ExchangeOptions.Read).Status);
        wire.Dispose();
        terminal.HangUp();
        var watch = Stopwatch.StartNew();

        Assert.Equal(ExchangeStatus.CableError, open.Send(0x01, ObdRequests.Vin, ExchangeOptions.Read).Status);
        open.Dispose();

        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 8);
    }

    [Fact]
    public void Un_puerto_que_no_existe_o_esta_ocupado_no_es_un_adaptador_malo()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var missing = Assert.ThrowsAny<BusOpenException>(() => AdapterBus.OpenSerial("/dev/no-existe", CarModel.Rapid));
        Assert.IsNotType<NotAnAdapterException>(missing);
        if (Environment.UserName == "root")
        {
            // A un administrador se le deja abrir también el que tiene otro programa: eso se comprueba en la integración continua.
            return;
        }

        using var terminal = new PseudoTerminal();
        using (terminal.TakeExclusively())
        {
            var busy = Assert.ThrowsAny<BusOpenException>(() => AdapterBus.OpenSerial(terminal.Port, CarModel.Rapid));
            Assert.IsNotType<NotAnAdapterException>(busy);
        }
    }
}
