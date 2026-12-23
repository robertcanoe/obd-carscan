using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>
/// Un puerto de verdad no espera: hay centralitas que piden tiempo, respuestas que llegan tarde y telegramas que no son
/// para esta petición. Ninguno debe tomarse por la respuesta, ni una espera agotada por un rechazo.
/// </summary>
public sealed class LateFrameTests : IDisposable
{
    private static readonly byte[] Busy = [0x7F, 0x14, 0x78];

    private readonly SimulatedCable _cable = new(DemoProfile.CreateCar());
    private readonly EdiabasBus _bus;

    public LateFrameTests() => _bus = EdiabasBus.OpenVirtual(_cable, OpenWrites.Lock);

    public void Dispose() => _bus.Dispose();

    private static SimulatedFrame Frame(int delayMs, params byte[] data) => SimulatedFrame.From(0x12, delayMs, data);

    [Fact]
    public void Una_escritura_espera_a_una_centralita_que_pide_tiempo_muchas_veces()
    {
        _cable.Script = (_, data) => data is [0x14, ..]
            ? [.. Enumerable.Range(0, 12).Select(i => Frame(i * 60, Busy)), Frame(800, 0x54, 0xFF, 0xFF)]
            : null;

        var exchange = _bus.Send(0x12, KwpRequests.ClearFaults, ExchangeOptions.Write);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Equal([0x54, 0xFF, 0xFF], exchange.Response!);
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void Si_nunca_termina_no_es_un_rechazo()
    {
        _cable.Script = (_, data) => data is [0x14, ..] ? [.. Enumerable.Range(0, 60).Select(i => Frame(i * 40, Busy))] : null;

        var exchange = _bus.Send(0x12, KwpRequests.ClearFaults, new ExchangeOptions(Retry: false, TimeoutMs: 300, PatienceMs: 700));

        Assert.Equal(ExchangeStatus.StillBusy, exchange.Status);
        Assert.Null(exchange.NegativeResponseCode);
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void Un_rechazo_tras_pedir_tiempo_si_es_un_rechazo()
    {
        _cable.Script = (_, data) => data is [0x14, ..]
            ? [Frame(5, Busy), Frame(50, Busy), Frame(100, 0x7F, 0x14, 0x22)]
            : null;

        var exchange = _bus.Send(0x12, KwpRequests.ClearFaults, ExchangeOptions.Write);

        Assert.Equal(ExchangeStatus.Rejected, exchange.Status);
        Assert.Equal((byte)0x22, exchange.NegativeResponseCode);
    }

    [Fact]
    public void Una_escritura_lenta_se_da_por_buena_cuando_llega()
    {
        // Más de lo que se espera en una lectura (1,2 s).
        _cable.Script = (_, data) => data is [0x14, ..] ? [Frame(1800, 0x54, 0xFF, 0xFF)] : null;

        var exchange = _bus.Send(0x12, KwpRequests.ClearFaults, ExchangeOptions.Write);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Single(_cable.Requests);
    }

    /// <summary>
    /// Tras cada «ocupada» el protocolo da cinco segundos, también en una lectura que normalmente espera poco más de uno.
    /// </summary>
    [Fact]
    public void Quien_pide_tiempo_lo_tiene()
    {
        _cable.Script = (_, data) => data is [0x18, ..]
            ? [Frame(5, 0x7F, 0x18, 0x78), Frame(40, 0x7F, 0x18, 0x78), Frame(2700, 0x58, 0x00)]
            : null;

        var exchange = _bus.Send(0x12, KwpRequests.Faults, ExchangeOptions.Read);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Single(_cable.Requests);
    }

    /// <summary>
    /// Regresión: una respuesta rezagada que se cuela antes del eco se tomaba por un cable roto, se cerraba la conexión y se
    /// perdía el escaneo.
    /// </summary>
    [Fact]
    public void Un_eco_cruzado_con_una_respuesta_rezagada_no_es_un_cable_roto()
    {
        var crossed = 0;
        _cable.EchoDelay = TimeSpan.FromMilliseconds(30);
        _cable.Script = (_, data) =>
        {
            byte[] answer = data is [0x14, ..] ? [0x54, 0xFF, 0xFF] : [0x58, 0x00];
            return crossed++ == 0 ? [Frame(5, 0x5A, 0x80), Frame(60, answer)] : [Frame(60, answer)];
        };

        // Una lectura se repite una vez.
        Assert.Equal(ExchangeStatus.Ok, _bus.Send(0x12, KwpRequests.Faults, ExchangeOptions.Read).Status);
        Assert.Equal(2, _cable.Requests.Count);

        // Una escritura, nunca: no se sabe si llegó.
        crossed = 0;
        _cable.ClearRequests();
        var write = _bus.Send(0x12, KwpRequests.ClearFaults, new ExchangeOptions(Retry: false, TimeoutMs: 400, PatienceMs: 2000));
        Assert.Equal(ExchangeStatus.CommError, write.Status);
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void Un_cable_sin_eco_si_es_un_cable_que_no_funciona()
    {
        _cable.NoVehicleSupply = true;

        Assert.Equal(ExchangeStatus.CableError, _bus.Send(0x12, KwpRequests.Faults, ExchangeOptions.Read).Status);
    }

    [Fact]
    public void Lo_que_contesta_otra_centralita_se_deja_pasar()
    {
        _cable.Script = (_, data) => data is [0x18, ..]
            ? [SimulatedFrame.From(0x40, 2, 0x58, 0x00), Frame(20, 0x58, 0x01, 0x4C, 0xE0, 0x24)]
            : null;

        var exchange = _bus.Send(0x12, KwpRequests.Faults, ExchangeOptions.Read);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Equal(0x4CE0, Assert.Single(FaultList.DecodeFaults(exchange.Response)).Code);
        Assert.Single(_cable.Requests);
    }

    /// <summary>Mismo servicio y otro identificador: la respuesta de los intervalos no es la de la memoria de información.</summary>
    [Fact]
    public void Una_respuesta_rezagada_del_mismo_servicio_no_se_confunde()
    {
        _cable.Script = (_, data) => data is [0x22, 0x20, 0x00]
            ? [Frame(2, 0x62, 0x10, 0x01), Frame(20, 0x62, 0x20, 0x00, 0x00)]
            : data is [0x17, 0x4A, 0x5E]
                ? [Frame(2, 0x57, 0x01, 0x4C, 0xE0, 0x21, 0x00), Frame(20, 0x57, 0x00)]
                : null;

        Assert.Equal([0x62, 0x20, 0x00, 0x00], _bus.Send(0x12, KwpRequests.InfoMemory, ExchangeOptions.Read).Response!);
        Assert.Equal([0x57, 0x00], _bus.Send(0x12, KwpRequests.FaultDetail(0x4A5E), ExchangeOptions.Read).Response!);
    }

    [Fact]
    public void Si_solo_contestan_a_otra_cosa_es_un_error_y_no_una_respuesta()
    {
        _cable.Script = (_, data) => data is [0x18, ..] ? [Frame(2, 0x54, 0xFF, 0xFF)] : null;

        var exchange = _bus.Send(0x12, KwpRequests.Faults, ExchangeOptions.Read);

        Assert.Equal(ExchangeStatus.CommError, exchange.Status);
        Assert.Null(exchange.Response);
    }

    [Fact]
    public void Una_centralita_lenta_no_se_pierde_en_la_busqueda_general()
    {
        _cable.Script = (target, data) => target == 0xEF
            ? [.. _cable.Car.Ecus.Select(e => SimulatedFrame.From(e.Address, e.Address == 0x63 ? 800 : 5, e.Respond(data)!))]
            : null;

        var replies = _bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional);

        Assert.Equal(16, replies.Count);
        Assert.Contains(replies, r => r.Address == 0x63 && r.IsOk);
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public void Lo_automatico_no_insiste()
    {
        _cable.IgnitionOn = false;

        Assert.Equal(ExchangeStatus.NoResponse,
            _bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Unattended).Status);

        Assert.Single(_cable.Requests);
    }
}
