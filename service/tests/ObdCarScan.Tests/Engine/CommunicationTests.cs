using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>Los ocho casos de comunicación de la sección 3.5 del roadmap (T-102).</summary>
public sealed class CommunicationTests : IDisposable
{
    private readonly SimulatedCable _cable = new(DemoProfile.CreateCar());
    private readonly EdiabasBus _bus;

    public CommunicationTests() => _bus = EdiabasBus.OpenVirtual(_cable, OpenWrites.Lock);

    public void Dispose() => _bus.Dispose();

    private Exchange Identify() => _bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Read);

    [Fact]
    public void GoodAnswerNeedsOneRequest()
    {
        var exchange = Identify();

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Equal(0x5A, exchange.Response![0]);
        Assert.Single(_cable.Requests);
        Assert.Equal(new byte[] { 0x1A, 0x80 }, _cable.Requests[0].Data);
    }

    [Fact]
    public void BusyEcuIsAwaitedWithoutRepeatingTheRequest()
    {
        _cable.Behaviour = (_, _) => Misbehaviour.Pending;

        var exchange = Identify();

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Single(_cable.Requests);
        Assert.True(exchange.Duration >= _cable.PendingDelay, $"{exchange.Duration}");
    }

    [Theory]
    [InlineData(Misbehaviour.ConditionsNotCorrect, 0x22)]
    [InlineData(Misbehaviour.ServiceNotSupported, 0x11)]
    public void RejectionKeepsTheReasonAndIsNotRepeated(Misbehaviour behaviour, int code)
    {
        _cable.Behaviour = (_, _) => behaviour;

        var exchange = Identify();

        Assert.Equal(ExchangeStatus.Rejected, exchange.Status);
        Assert.Equal((byte)code, exchange.NegativeResponseCode);
        Assert.Single(_cable.Requests);
    }

    [Theory]
    [InlineData(Misbehaviour.Silent, ExchangeStatus.NoResponse)]
    [InlineData(Misbehaviour.BadChecksum, ExchangeStatus.CommError)]
    [InlineData(Misbehaviour.Truncated, ExchangeStatus.CommError)]
    public void ReadsAreRetriedOnce(Misbehaviour behaviour, ExchangeStatus expected)
    {
        _cable.Behaviour = (_, _) => behaviour;

        var exchange = Identify();

        Assert.Equal(expected, exchange.Status);
        Assert.Null(exchange.Response);
        Assert.Equal(2, _cable.Requests.Count);
        Assert.True(exchange.Duration < TimeSpan.FromSeconds(5), $"{exchange.Duration}");
    }

    [Theory]
    [InlineData(Misbehaviour.Silent)]
    [InlineData(Misbehaviour.BadChecksum)]
    [InlineData(Misbehaviour.Truncated)]
    public void WritesAreNeverRetried(Misbehaviour behaviour)
    {
        _cable.Behaviour = (_, _) => behaviour;

        var exchange = _bus.Send(0x12, KwpRequests.ClearFaults, ExchangeOptions.Write);

        Assert.False(exchange.IsOk);
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void ReadOptionsAreRestoredAfterAWrite()
    {
        _bus.Send(0x12, KwpRequests.ClearFaults, ExchangeOptions.Write);
        _cable.ClearRequests();
        _cable.Behaviour = (_, _) => Misbehaviour.Silent;

        Identify();

        Assert.Equal(2, _cable.Requests.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void UnpluggedCableIsACableError(bool usb, bool obd)
    {
        _cable.Unplugged = usb;
        _cable.NoVehicleSupply = obd;

        var exchange = Identify();

        Assert.Equal(ExchangeStatus.CableError, exchange.Status);
        // Sin eco se prueba una vez más, por si solo se había perdido ese telegrama.
        Assert.Equal(usb ? 0 : 2, _cable.Requests.Count);
        Assert.True(exchange.Duration < TimeSpan.FromSeconds(3), $"{exchange.Duration}");
    }

    [Fact]
    public void WorksAgainWhenTheCableReturns()
    {
        _cable.NoVehicleSupply = true;
        Assert.Equal(ExchangeStatus.CableError, Identify().Status);

        _cable.NoVehicleSupply = false;

        Assert.Equal(ExchangeStatus.Ok, Identify().Status);
    }

    [Fact]
    public void FunctionalRequestCollectsEveryAnswer()
    {
        var replies = _bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional);

        Assert.Equal(16, replies.Count);
        Assert.All(replies, r => Assert.Equal(ExchangeStatus.Ok, r.Status));
        Assert.Equal(_cable.Car.Ecus.Select(e => e.Address), replies.Select(r => r.Address));
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void FunctionalRequestWithNobodyThereIsAnErrorNotAnEmptyList()
    {
        _cable.IgnitionOn = false;

        var replies = _bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional);

        var only = Assert.Single(replies);
        Assert.Equal(ExchangeStatus.NoResponse, only.Status);
        // Una sola pregunta: si alguna centralita contestara tarde a la primera, contestaría dos veces.
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void GarbledFunctionalAnswerIsReported()
    {
        _cable.Behaviour = (address, _) => address == 0x40 ? Misbehaviour.BadChecksum : Misbehaviour.None;

        var replies = _bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional);

        Assert.Contains(replies, r => r.Status == ExchangeStatus.CommError);
        Assert.Contains(replies, r => r.Status == ExchangeStatus.Ok);
    }
}
