using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Service.Live;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Simulator;

/// <summary>El F31 simulado, y lo que comparte de verdad con el E90.</summary>
public sealed class SimulatedTouringTests
{
    private readonly SimulatedCar _car = DemoProfile.CreateCar(CarModel.F31);

    [Fact]
    public void Todas_sus_centralitas_se_reconocen_y_su_detalle_se_entiende()
    {
        Assert.Equal(14, _car.Ecus.Count);
        var codes = new List<int>();
        foreach (var ecu in _car.Ecus)
        {
            var identity = Identification.DecodeUds(ecu.Respond(UdsRequests.Identification)!);
            Assert.Equal(ecu.Variant!.Sgbd,
                VariantResolver.Resolve(DemoProfile.Store.Routing, ecu.Address, identity.VariantIndex, null).Sgbd);
            FaultList.DecodeUdsInfoMemory(ecu.Respond(UdsRequests.InfoMemory)!);
            foreach (var fault in FaultList.DecodeUdsFaults(ecu.Respond(UdsRequests.Faults)!))
            {
                var detail = UdsFaultDetail.Decode(fault.Code, ecu.Respond(UdsRequests.FaultSnapshot(fault.Code)),
                    ecu.Respond(UdsRequests.FaultCounters(fault.Code)), ecu.Variant!);
                Assert.True(detail.Frequency > 0);
                Assert.All(detail.Records, r => Assert.InRange(r.MileageKm!.Value, 100_000, 148_320));
                codes.Add(fault.Code);
            }
        }

        Assert.Equal([0x242000, 0x24E200, 0x80402F, 0xB7F80F, 0x804911], codes);
        Assert.Equal(SimulatedCar.DemoTouringVin, Vin.DecodeUds(_car.Ecu(0x10).Respond(UdsRequests.Vin)!));
    }

    [Fact]
    public void Cada_generacion_atiende_a_su_direccion_general_y_rechaza_las_preguntas_de_la_otra()
    {
        // El mismo cable, que se pasa de un coche al otro.
        var cable = new SimulatedCable(_car);
        using var bus = EdiabasBus.OpenVirtual(cable);
        Assert.Equal(14, bus.SendFunctional(UdsRequests.Identification, ExchangeOptions.Functional).Count(r => r.IsOk));
        Assert.Equal(ExchangeStatus.NoResponse,
            Assert.Single(bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional)).Status);
        // Así es como se sabe cuál está enchufado.
        Assert.Equal(ExchangeStatus.Rejected, bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Unattended).Status);

        cable.Car = DemoProfile.CreateCar();

        Assert.Equal(16, bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional).Count(r => r.IsOk));
        Assert.Equal(ExchangeStatus.NoResponse,
            Assert.Single(bus.SendFunctional(UdsRequests.Identification, ExchangeOptions.Functional)).Status);
        Assert.Equal(ExchangeStatus.Rejected, bus.Send(0x12, UdsRequests.Identification, ExchangeOptions.Unattended).Status);
    }

    /// <summary>Los paneles de serie valen para los dos: sus DDE llaman igual a esos valores y los miden en la misma unidad.</summary>
    [Fact]
    public void Los_valores_de_los_paneles_de_serie_estan_en_los_dos_coches_con_la_misma_escala()
    {
        var e90 = DemoProfile.Variant("d71n47c0");
        var f31 = DemoProfile.Variant("d72n47a0");
        // El perfil inventado no los lleva todos.
        var names = PanelStore.Defaults.SelectMany(p => p.Parameters).Distinct().Where(n => e90.Parameter(n) is not null).ToList();
        Assert.True(names.Count >= 25, $"{names.Count}");
        foreach (var name in names)
        {
            var (mine, other) = (e90.Parameter(name)!, f31.Parameter(name)!);
            Assert.Equal((mine.Unit, mine.Multiplier, mine.Divisor, mine.Offset), (other.Unit, other.Multiplier, other.Divisor, other.Offset));
            Assert.NotEqual(mine.Id, other.Id);
            Assert.True(UdsRequests.IsMeasurement((byte)(other.Id >> 8)), name);
            LiveData.DecodeUds(_car.Ecu(0x12).Respond(UdsRequests.Value(other.Id))!, other);
        }
    }
}
