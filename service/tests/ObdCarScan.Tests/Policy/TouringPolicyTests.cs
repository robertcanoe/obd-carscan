using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Policy;

/// <summary>El F31 es de solo lectura por partida doble: por el cierre de siempre y porque no se reconoce ninguna escritura suya.</summary>
public sealed class TouringPolicyTests
{
    private static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

    [Theory]
    [InlineData(0x12, "22 F1 50")]
    [InlineData(0x72, "19 02 0C")]
    [InlineData(0x40, "22 20 00")]
    [InlineData(0x63, "19 04 B7 F8 0F FF")]
    [InlineData(0x63, "19 06 B7 F8 0F FF")]
    [InlineData(0x10, "22 F1 90")]
    [InlineData(0x12, "22 F1 01")]
    [InlineData(0x12, "22 59 55")]
    public void Sus_lecturas_se_permiten(int address, string hex)
    {
        var decision = OperationPolicy.Default().Check(
            (byte)address, Bytes(hex), Addressing.Physical, DemoProfile.Variant("d72n47a0"));

        Assert.True(decision.Allowed, decision.Reason);
        Assert.Equal(OperationClass.Read, decision.Rule!.Class);
    }

    [Theory]
    // El bastidor y los datos del motor, solo a quien los tiene.
    [InlineData(0x40, "22 F1 90")]
    [InlineData(0x40, "22 F1 01")]
    [InlineData(0x72, "22 59 55")]
    // Identificadores fuera de lo que publica la DDE: ahí está, por ejemplo, el inmovilizador.
    [InlineData(0x12, "22 C0 00")]
    [InlineData(0x12, "22 F1 8C")]
    [InlineData(0x12, "22 3F FF")]
    [InlineData(0x12, "22 60 00")]
    // Dentro del tramo, pero no está en el catálogo.
    [InlineData(0x12, "22 40 00")]
    // Las tres lecturas del catálogo que piden argumentos, devuelven una tabla o son una orden.
    [InlineData(0x12, "22 4F 10")]
    [InlineData(0x12, "22 4F 11")]
    [InlineData(0x12, "22 4F 12")]
    // Lo que se lee así en un E90.
    [InlineData(0x12, "2C 10 59 55")]
    [InlineData(0x12, "19 02 FF")]
    [InlineData(0x12, "19 0A")]
    [InlineData(0x12, "19 04 24 20 00 01")]
    public void Lo_demas_no(int address, string hex) => Assert.False(OperationPolicy.Default().Check(
        (byte)address, Bytes(hex), Addressing.Physical, DemoProfile.Variant("d72n47a0")).Allowed);

    [Fact]
    public void Los_valores_de_un_coche_no_se_le_piden_al_otro()
    {
        var policy = OperationPolicy.Default();

        Assert.False(policy.Check(0x12, Bytes("22 59 55"), Addressing.Physical, DemoProfile.Variant("d71n47c0")).Allowed);
        Assert.False(policy.Check(0x12, Bytes("22 59 55"), Addressing.Physical, null).Allowed);
        Assert.True(policy.Check(0x12, Bytes("2C 10 18 81"), Addressing.Physical, DemoProfile.Variant("d71n47c0")).Allowed);
    }

    [Fact]
    public void A_todas_a_la_vez_solo_se_les_pregunta_quien_son()
    {
        var policy = OperationPolicy.Default();

        Assert.True(policy.Check(0xDF, Bytes("22 F1 50"), Addressing.Functional, null).Allowed);
        foreach (var hex in new[] { "19 02 0C", "22 20 00", "22 F1 90", "22 F1 01", "22 59 55", "14 FF FF FF", "3E 80", "28 03 01" })
        {
            Assert.False(policy.Check(0xDF, Bytes(hex), Addressing.Functional, null).Allowed, hex);
        }
    }

    /// <summary>Lo que en UDS borra, cambia de sesión, desbloquea, escribe, acciona o programa: no lo reconoce ni el último punto.</summary>
    [Theory]
    [InlineData("14 FF FF FF")]
    [InlineData("14 24 20 00")]
    [InlineData("10 01")]
    [InlineData("10 02")]
    [InlineData("10 03")]
    [InlineData("11 01")]
    [InlineData("27 11")]
    [InlineData("28 01 01")]
    [InlineData("2C 01 F3 03 59 55 01 02")]
    [InlineData("2C 03 F3 03")]
    [InlineData("2E 10 02 01")]
    [InlineData("2F 40 01 03")]
    [InlineData("31 01 0F 06")]
    [InlineData("31 01 10 02")]
    [InlineData("34 00 44")]
    [InlineData("36 01")]
    [InlineData("37")]
    [InlineData("3D 14 00")]
    [InlineData("3E 80")]
    [InlineData("85 02")]
    [InlineData("23 24 00 00 00 00 00 10")]
    public void Ninguna_escritura_suya_llega_al_cable_ni_con_el_cierre_abierto(string hex)
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar(CarModel.F31));
        var request = Bytes(hex);

        foreach (var writes in new[] { WriteLock.Closed, OpenWrites.Lock })
        {
            using var bus = EdiabasBus.OpenVirtual(cable, writes);
            Assert.Throws<WriteBlockedException>(() => bus.Send(0x12, request, ExchangeOptions.Write));
            Assert.Throws<WriteBlockedException>(() => bus.SendFunctional(request, ExchangeOptions.Functional));
        }

        Assert.Null(HardLimits.Shape(request));
        Assert.Empty(cable.Requests);
    }

    [Fact]
    public void Con_cualquier_autorizacion_la_fuente_del_F31_se_niega_a_borrar()
    {
        var engine = DemoProfile.Variant("d71n47c0");
        var policy = OperationPolicy.Default(simulatedCable: true);
        var cable = new SimulatedCable(DemoProfile.CreateCar(CarModel.F31));
        using var bus = EdiabasBus.OpenVirtual(cable, OpenWrites.Lock);
        var guarded = new GuardedBus(bus, policy, _ => engine, new Silent(), Parked.Yes, OpenWrites.Lock);
        var grant = policy.TryGrant(0x12, KwpRequests.ClearFaults, engine, DateTimeOffset.UtcNow, out _)!;

        Assert.Throws<WriteBlockedException>(() => new UdsSource(guarded).ClearFaults(grant));
        // Ni siquiera hay con qué pedirla: sus variantes no la documentan.
        Assert.Null(policy.TryGrant(0x12, KwpRequests.ClearFaults, DemoProfile.Variant("d72n47a0"), DateTimeOffset.UtcNow, out _));
        Assert.Empty(cable.Requests);
    }

    [Fact]
    public void De_ningun_modulo_del_F31_se_dice_que_se_pueda_escribir() =>
        Assert.All(CarModel.F31.Modules, m => Assert.False(string.IsNullOrEmpty(m.NoWriteReason), m.ShortName));

    [Fact]
    public void Sin_constar_que_esta_parado_solo_se_habla_con_la_DDE()
    {
        var engine = DemoProfile.Variant("d72n47a0");
        var cable = new SimulatedCable(DemoProfile.CreateCar(CarModel.F31));
        using var bus = EdiabasBus.OpenVirtual(cable);
        var guarded = new GuardedBus(bus, OperationPolicy.Default(), _ => engine, new Silent(), new Parked("se mueve"), WriteLock.Closed);

        Assert.True(guarded.Read(0x12, UdsRequests.Identification).IsOk);
        Assert.True(guarded.Read(0x12, UdsRequests.Value(0x520D)).IsOk);
        Assert.Throws<MotionInterlockException>(() => guarded.Read(0x12, UdsRequests.Faults));
        Assert.Throws<MotionInterlockException>(() => guarded.Read(0x10, UdsRequests.Vin));
        Assert.Throws<MotionInterlockException>(() => guarded.Read(0x29, UdsRequests.Identification));
        Assert.Throws<MotionInterlockException>(() => guarded.Broadcast(UdsRequests.Identification));

        Assert.Equal(2, cable.Requests.Count);
        Assert.All(cable.Requests, r => Assert.Equal(0x12, r.Target));
    }

    private sealed class Silent : IExchangeLog
    {
        public void Exchanged(Exchange exchange, Addressing addressing)
        {
        }

        public void Denied(byte address, ReadOnlyMemory<byte> request, string reason)
        {
        }
    }
}
