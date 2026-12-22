using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>
/// El puerto falla en cada una de sus operaciones, en cada llamada y con cada excepción que puede dar un puerto serie de .NET.
/// Nunca se escapa nada: es un fallo del cable, o de la comunicación, y al arreglarse se sigue.
/// </summary>
public sealed class PortFailureTests
{
    private static readonly (string Name, Func<Exception>? Make)[] Errors =
    [
        ("dice que no", null),
        ("IOException", () => new IOException("Input/output error")),
        ("InvalidOperationException", () => new InvalidOperationException("The port is closed.")),
        ("ObjectDisposedException", () => new ObjectDisposedException("SerialStream")),
        ("UnauthorizedAccessException", () => new UnauthorizedAccessException("Access to the port is denied.")),
        ("TimeoutException", () => new TimeoutException("The operation has timed out.")),
    ];

    public static TheoryData<PortStep, int, string> Cases()
    {
        var cases = new TheoryData<PortStep, int, string>();
        foreach (var step in Enum.GetValues<PortStep>())
        {
            foreach (var (name, make) in Errors)
            {
                // Que «vaciar la entrada» diga que no es que no haga nada: no es un fallo.
                if (step != PortStep.Discard || make is not null)
                {
                    cases.Add(step, 1, name);
                    cases.Add(step, 3, name);
                }
            }
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Nunca_se_escapa_y_al_arreglarse_se_sigue(PortStep step, int from, string error)
    {
        var port = new FailingPort(new SimulatedCable(DemoProfile.CreateCar()));
        using var bus = EdiabasBus.OpenVirtual(port);
        Assert.True(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Unattended).IsOk);
        port.Prepare(step, from, Errors.Single(e => e.Name == error).Make);

        // Con otros tiempos cada vez, para que también se tenga que configurar.
        var results = new List<Exchange>
        {
            bus.Send(0x12, KwpRequests.Identification, new ExchangeOptions(Retry: false, TimeoutMs: 150, PatienceMs: 500)),
            bus.Send(0x12, KwpRequests.Faults, new ExchangeOptions(Retry: true, TimeoutMs: 160, PatienceMs: 500)),
        };
        results.AddRange(bus.SendFunctional(KwpRequests.Identification, new ExchangeOptions(Retry: false, TimeoutMs: 170, PatienceMs: 1500)));

        Assert.True(port.Failures > 0, "El fallo preparado no se ha llegado a dar.");
        Assert.Contains(results, r => !r.IsOk);
        Assert.All(results.Where(r => !r.IsOk),
            r => Assert.True(r.Status is ExchangeStatus.CableError or ExchangeStatus.CommError or ExchangeStatus.NoResponse, $"{r.Status}: {r.Error}"));
        // Lo que se da por bueno es la respuesta entera, no un trozo.
        Assert.All(results.Where(r => r is { IsOk: true, Address: 0x12 }), r => Assert.True(KwpRequests.IsAnswerTo(r.Request, r.Response)));

        port.Repair();
        Assert.True(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Unattended).IsOk);
    }
}
