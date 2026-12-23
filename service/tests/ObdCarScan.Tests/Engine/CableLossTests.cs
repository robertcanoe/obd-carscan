using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>
/// El cable desaparece en cualquier momento. Con un puerto de verdad también falla cambiar la velocidad o las líneas de
/// control, y eso ocurre antes de enviar nada: el motor lo lanza como excepción y no puede escaparse.
/// </summary>
public sealed class CableLossTests
{
    [Fact]
    public void Si_desaparece_al_cambiar_de_tiempos_es_un_fallo_del_cable_y_no_una_excepcion()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        using var bus = EdiabasBus.OpenVirtual(cable);
        Assert.True(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Read).IsOk);
        cable.ClearRequests();
        cable.Unplugged = true;

        // Otra espera distinta: hay que volver a configurar el puerto.
        var exchange = bus.Send(0x12, KwpRequests.Identification, new ExchangeOptions(Retry: true, TimeoutMs: 700, PatienceMs: 2000));

        Assert.Equal(ExchangeStatus.CableError, exchange.Status);
        Assert.Equal("EDIABAS_IFH_0041", exchange.Error);
        Assert.Empty(cable.Requests);
    }

    [Fact]
    public void La_busqueda_general_tambien_lo_cuenta_como_fallo_del_cable()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        using var bus = EdiabasBus.OpenVirtual(cable);
        cable.Unplugged = true;

        var only = Assert.Single(bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional));

        Assert.Equal(ExchangeStatus.CableError, only.Status);
    }

    [Fact]
    public void Tras_un_fallo_a_medias_el_puerto_se_configura_entero_otra_vez()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        using var bus = EdiabasBus.OpenVirtual(cable);
        Assert.True(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Read).IsOk);
        cable.Unplugged = true;
        Assert.False(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Functional).IsOk);
        cable.Unplugged = false;

        // Los tiempos de antes del fallo: si se dieran por puestos, el motor seguiría sin configurar.
        Assert.True(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Read).IsOk);
    }
}
