using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Simulator;

/// <summary>El coche simulado contesta a las peticiones del anexo E con respuestas decodificables.</summary>
public sealed class SimulatedCarTests
{
    private readonly SimulatedCar _car = DemoProfile.CreateCar();

    private static byte[] Ask(SimulatedEcu ecu, byte[] request) => ecu.Respond(request)!;

    [Fact]
    public void HasSixteenModulesAndOneUnidentified()
    {
        Assert.Equal(16, _car.Ecus.Count);
        foreach (var ecu in _car.Ecus.Where(e => e.Address != 0x92))
        {
            Identification.Decode(Ask(ecu, KwpRequests.Identification));
        }

        Assert.Equal(2, Ask(_car.Ecu(0x92), KwpRequests.Identification).Length);
    }

    [Fact]
    public void EveryStoredFaultHasADecodableDetail()
    {
        var codes = 0;
        foreach (var ecu in _car.Ecus.Where(e => e.Variant is not null))
        {
            foreach (var fault in FaultList.DecodeFaults(Ask(ecu, KwpRequests.Faults)))
            {
                var detail = FaultDetail.Decode(Ask(ecu, KwpRequests.FaultDetail(fault.Code)), ecu.Variant!);
                Assert.Equal(fault.Code, detail!.Code);
                Assert.NotEmpty(detail.Records);
                codes++;
            }

            FaultList.DecodeInfoMemory(Ask(ecu, KwpRequests.InfoMemory));
        }

        Assert.Equal(7, codes);
    }

    [Fact]
    public void ReportsServiceIntervalsOrRejects()
    {
        foreach (var ecu in _car.Ecus)
        {
            var answer = Ask(ecu, KwpRequests.ServiceIntervals);
            if (ecu.Address is 0x12 or 0x29 or 0x60 or 0x78)
            {
                Assert.NotEmpty(ServiceInterval.Decode(answer));
            }
            else
            {
                Assert.Equal(0x7F, answer[0]);
            }
        }
    }

    [Fact]
    public void OnlyTheCasKnowsTheVin()
    {
        Assert.Equal(SimulatedCar.DemoVin, Vin.Decode(Ask(_car.Ecu(0x40), KwpRequests.Vin)));
        Assert.Equal(0x7F, Ask(_car.Ecu(0x12), KwpRequests.Vin)[0]);
    }

    [Fact]
    public void LiveDataIsDefinedOnceAndThenReread()
    {
        var engine = _car.Ecu(0x12);
        var rpm = engine.Variant!.Parameter("INMOT")!;
        var coolant = engine.Variant.Parameter("OBD_PID05_CEngDsT_tSens")!;

        var first = LiveData.Decode(Ask(engine, KwpRequests.LiveDefine([rpm.Id, coolant.Id])), [rpm, coolant]);
        var second = LiveData.Decode(Ask(engine, KwpRequests.LiveReread), [rpm, coolant]);

        Assert.InRange(first[0].Value, 800, 860);
        Assert.Equal(84, second[1].Value);
    }

    [Fact]
    public void ClearingKeepsTheFaultsThatAreStillPresent()
    {
        var engine = _car.Ecu(0x12);

        Assert.Equal(0x54, Ask(engine, KwpRequests.ClearFaults)[0]);

        var remaining = Assert.Single(FaultList.DecodeFaults(Ask(engine, KwpRequests.Faults)));
        Assert.Equal(0x4CE0, remaining.Code);
    }
}
