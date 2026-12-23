using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Engine;
using ObdCarScan.CableSimulator;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Policy;

public sealed class PolicyTests
{
    private static readonly VariantData Engine = DemoProfile.Variant("d71n47c0");

    private static OperationPolicy Documented(params VariantData[] variants)
    {
        var documented = string.Join(',', variants.Select(v => $"\"{v.Sgbd}\":\"{v.Fingerprint}\""));
        var json = $$"""
            {"version":1,"rules":[
              {"id":"faults","title":"Lista","class":0,"request":"18 02 FF FF"},
              {"id":"live","title":"Datos","class":0,"request":"2C 10 *","addresses":["12"]},
              {"id":"clear","title":"Borrar averías","class":2,"request":"14 FF FF","addresses":["12","55"]}
            ],"documentedVariants":{ {{documented}} }
            }
            """;
        return new OperationPolicy(PolicyDocument.Parse(json));
    }

    [Theory]
    [InlineData("31 01 0F")]
    [InlineData("2E F1 90 41")]
    [InlineData("11 01")]
    [InlineData("10 85")]
    [InlineData("27 01")]
    [InlineData("34 00 00")]
    [InlineData("3D 00 00 01 FF")]
    [InlineData("14 00 00")]
    public void Lo_desconocido_se_rechaza(string hex)
    {
        var decision = OperationPolicy.Default().Check(0x12, Bytes(hex), Addressing.Physical, Engine);
        Assert.False(decision.Allowed);
    }

    [Theory]
    [InlineData(0x12, "1A 80")]
    [InlineData(0x72, "18 02 FF FF")]
    [InlineData(0x00, "22 20 00")]
    [InlineData(0x40, "22 10 10")]
    [InlineData(0x60, "22 10 01")]
    [InlineData(0x72, "17 9C B2")]
    public void Las_lecturas_del_anexo_E_se_permiten(int address, string hex)
    {
        var decision = OperationPolicy.Default().Check((byte)address, Bytes(hex), Addressing.Physical, null);
        Assert.True(decision.Allowed, decision.Reason);
        Assert.Equal(OperationClass.Read, decision.Rule!.Class);
    }

    [Fact]
    public void A_todas_las_centralitas_a_la_vez_solo_se_pregunta_quien_son()
    {
        var policy = OperationPolicy.Default();
        Assert.True(policy.Check(0xEF, Bytes("1A 80"), Addressing.Functional, null).Allowed);
        Assert.False(policy.Check(0xEF, Bytes("18 02 FF FF"), Addressing.Functional, null).Allowed);
        Assert.False(policy.Check(0xEF, Bytes("14 FF FF"), Addressing.Functional, null).Allowed);
    }

    [Fact]
    public void Las_reglas_prohibidas_se_descartan_aunque_esten_en_la_lista()
    {
        var document = PolicyDocument.Parse("""
            {"version":1,"rules":[
              {"id":"flash","title":"x","class":2,"request":"14 FF FF","addresses":["12"],"job":"FLASH_LOESCHEN"},
              {"id":"ews","title":"x","class":0,"request":"18 02 FF FF","job":"EWS_STARTWERT"},
              {"id":"brake","title":"x","class":2,"request":"14 FF FF","addresses":["29"]},
              {"id":"lights","title":"x","class":2,"request":"14 FF FF","addresses":["12","72"]},
              {"id":"routine","title":"x","class":0,"request":"31 01 ??"},
              {"id":"everywhere","title":"x","class":2,"request":"14 FF FF"},
              {"id":"lying","title":"x","class":0,"request":"14 FF FF","addresses":["12"]},
              {"id":"ok","title":"x","class":0,"request":"18 02 FF FF"}
            ]}
            """);

        Assert.Equal("ok", Assert.Single(document.Rules).Id);
        Assert.Equal(7, document.Discarded.Count);
    }

    [Theory]
    [InlineData("FLASH_LOESCHEN")]
    [InlineData("SPEICHER_SCHREIBEN")]
    [InlineData("EWS4_SK_LESEN")]
    [InlineData("ISN_LESEN")]
    [InlineData("C_FG_SCHREIBEN")]
    [InlineData("STEUERN_FAHRGESTELLNUMMER")]
    [InlineData("TEL_ROH")]
    [InlineData("SLEEP_MODE")]
    [InlineData("FS_LOESCHEN_FUNKTIONAL")]
    [InlineData("STEUERN_DRV")]
    public void Los_trabajos_de_la_seccion_7_5_estan_prohibidos(string job) =>
        Assert.True(HardLimits.IsProhibitedJob(job));

    [Theory]
    [InlineData("FS_LESEN")]
    [InlineData("FS_LOESCHEN")]
    [InlineData("STATUS_MESSWERTBLOCK_LESEN")]
    public void Leer_y_borrar_averias_no_estan_prohibidos(string job) => Assert.False(HardLimits.IsProhibitedJob(job));

    [Fact]
    public void Escribir_exige_variante_madura_y_las_tablas_que_se_comprobaron()
    {
        var clear = Bytes("14 FF FF");
        var policy = Documented(Engine);

        Assert.True(policy.Check(0x12, clear, Addressing.Physical, Engine).Allowed);
        Assert.False(policy.Check(0x12, clear, Addressing.Physical, null).Allowed);
        Assert.False(policy.Check(0x12, clear, Addressing.Physical, DemoProfile.Variant("d71n47a0")).Allowed);
        // Otra huella: la variante queda en solo lectura.
        var changed = OperationPolicy.Default().Check(0x12, clear, Addressing.Physical, Engine);
        Assert.False(changed.Allowed);
        Assert.Contains("solo lectura", changed.Reason, StringComparison.Ordinal);
        Assert.True(OperationPolicy.Default().Check(0x12, Bytes("18 02 FF FF"), Addressing.Physical, Engine).Allowed);
    }

    /// <summary>
    /// Regresión: solo estaban prohibidos airbag, DSC, EPS y CAS, y se ofrecía borrar en la pasarela, el cuadro y el módulo
    /// de luces, que BMW reconoce que puede averiarse durante una diagnosis.
    /// </summary>
    [Fact]
    public void Solo_se_escribe_en_una_lista_cerrada_de_modulos_diga_lo_que_diga_el_fichero()
    {
        var everywhere = new PolicyDocument(
            [new PolicyRule("clear", "Borrar", OperationClass.ServiceWrite, [0x14, 0xFF, 0xFF], false,
                [.. Enumerable.Range(0, 256).Select(a => (byte)a)], false)],
            new Dictionary<string, string> { [Engine.Sgbd] = Engine.Fingerprint }, []);
        var policy = new OperationPolicy(everywhere);

        var written = Enumerable.Range(0, 256)
            .Where(a => policy.Check((byte)a, Bytes("14 FF FF"), Addressing.Physical, Engine).Allowed);

        Assert.Equal([0x12, 0x17, 0x18, 0x55, 0x56, 0x63, 0x78], written);
        // Y coincide con lo que se explica de cada módulo y con la lista que viaja en el programa.
        Assert.Equal(HardLimits.Writable.Order(), E90Modules.All.Where(m => m.NoWriteReason is null).Select(m => m.Address).Order());
        var embedded = PolicyDocument.LoadEmbedded();
        Assert.Empty(embedded.Discarded);
        Assert.Equal(HardLimits.Writable.Order(),
            embedded.Rules.Single(r => r.Class == OperationClass.ServiceWrite).Addresses!.Order());
        Assert.Subset(HardLimits.Writable.ToHashSet(), HardLimits.Comfort.ToHashSet());
    }

    /// <summary>Ni con el cable simulado: si BMW no documenta la petición para esa variante, no se envía.</summary>
    [Fact]
    public void Sin_documentacion_del_borrado_no_se_borra()
    {
        var radio = DemoProfile.Variant("rad2");
        foreach (var policy in new[] { Documented(radio), OperationPolicy.Default(simulatedCable: true) })
        {
            var decision = policy.Check(0x55, Bytes("14 FF FF"), Addressing.Physical, radio);
            Assert.False(decision.Allowed);
            Assert.Contains("no documenta", decision.Reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void En_vivo_solo_parametros_del_catalogo_y_como_mucho_24()
    {
        var policy = OperationPolicy.Default();
        var known = Engine.Parameters.First(p => p.Size > 0).Id;
        var request = new List<byte> { 0x2C, 0x10, (byte)(known >> 8), (byte)known };
        Assert.True(policy.Check(0x12, [.. request], Addressing.Physical, Engine).Allowed);
        Assert.False(policy.Check(0x12, Bytes("2C 10 FF FE"), Addressing.Physical, Engine).Allowed);
        Assert.False(policy.Check(0x12, [.. request], Addressing.Physical, null).Allowed);
        Assert.False(policy.Check(0x72, [.. request], Addressing.Physical, Engine).Allowed);

        var many = new List<byte> { 0x2C, 0x10 };
        for (var i = 0; i < 25; i++)
        {
            many.AddRange([(byte)(known >> 8), (byte)known]);
        }

        Assert.False(policy.Check(0x12, [.. many], Addressing.Physical, Engine).Allowed);
    }

    [Fact]
    public void Una_autorizacion_sirve_una_vez_y_caduca()
    {
        var time = new ManualTime();
        var policy = Documented(Engine);
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        var log = new RecordingLog();
        using var bus = EdiabasBus.OpenVirtual(cable, OpenWrites.Lock);
        var guarded = new GuardedBus(bus, policy, _ => Engine, log, Parked.Yes, OpenWrites.Lock, time);

        var grant = policy.TryGrant(0x12, Bytes("14 FF FF"), Engine, time.GetUtcNow(), out var decision);
        Assert.NotNull(grant);
        Assert.True(decision.Allowed);
        Assert.Equal(ExchangeStatus.Ok, guarded.Write(grant).Status);
        Assert.Throws<PolicyViolationException>(() => guarded.Write(grant));

        var late = policy.TryGrant(0x12, Bytes("14 FF FF"), Engine, time.GetUtcNow(), out _)!;
        time.Advance(OperationPolicy.GrantLifetime + TimeSpan.FromSeconds(1));
        Assert.Throws<PolicyViolationException>(() => guarded.Write(late));

        Assert.Single(cable.Requests, r => r.Data is [0x14, 0xFF, 0xFF]);
        Assert.Equal(2, log.DeniedRequests);
    }

    [Fact]
    public void Las_escrituras_no_se_envian_por_el_camino_de_las_lecturas()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        var log = new RecordingLog();
        using var bus = EdiabasBus.OpenVirtual(cable, OpenWrites.Lock);
        var guarded = new GuardedBus(bus, Documented(Engine), _ => Engine, log, Parked.Yes, OpenWrites.Lock);

        Assert.Throws<PolicyViolationException>(() => guarded.Read(0x12, Bytes("14 FF FF")));
        Assert.Throws<PolicyViolationException>(() => guarded.Read(0x12, Bytes("31 01 0F")));
        Assert.Throws<PolicyViolationException>(() => guarded.Broadcast(Bytes("14 FF FF")));
        Assert.Empty(cable.Requests);
        Assert.Equal(3, log.DeniedRequests);
    }

    /// <summary>
    /// En el único punto de salida: en marcha, o sin saberlo, a las centralitas que no son la DDE no les llega nada, y a
    /// la DDE solo lo necesario para saber cuál es y si el coche se mueve.
    /// </summary>
    [Fact]
    public void Sin_constar_que_esta_parado_solo_se_habla_con_la_DDE()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        var log = new RecordingLog();
        var time = new ManualTime();
        var policy = Documented(Engine);
        using var bus = EdiabasBus.OpenVirtual(cable, OpenWrites.Lock);
        var guarded = new GuardedBus(bus, policy, _ => Engine, log, new Parked("se mueve"), OpenWrites.Lock, time);
        var rpm = Engine.Parameter("INMOT")!.Id;

        guarded.Read(0x12, [0x2C, 0x10, (byte)(rpm >> 8), (byte)rpm]);
        Assert.Single(cable.Requests);

        Assert.Throws<MotionInterlockException>(() => guarded.Read(0x12, Bytes("18 02 FF FF")));
        Assert.Throws<MotionInterlockException>(() => guarded.Read(0x01, Bytes("18 02 FF FF")));
        var grant = policy.TryGrant(0x12, Bytes("14 FF FF"), Engine, time.GetUtcNow(), out _)!;
        Assert.Throws<MotionInterlockException>(() => guarded.Write(grant));
        var everyone = new GuardedBus(bus, OperationPolicy.Default(), _ => Engine, log, new Parked("se mueve"), OpenWrites.Lock, time);
        Assert.Throws<MotionInterlockException>(() => everyone.Broadcast(Bytes("1A 80")));
        Assert.Throws<MotionInterlockException>(() => everyone.Read(0x29, Bytes("1A 80")));
        everyone.Read(0x12, Bytes("1A 80"));

        Assert.Equal(2, cable.Requests.Count);
        Assert.All(cable.Requests, r => Assert.Equal(0x12, r.Target));
        Assert.Equal(5, log.DeniedRequests);
    }

    private static byte[] Bytes(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

    private sealed class RecordingLog : IExchangeLog
    {
        public int DeniedRequests { get; private set; }

        public void Exchanged(Exchange exchange, Addressing addressing)
        {
        }

        public void Denied(byte address, ReadOnlyMemory<byte> request, string reason) => DeniedRequests++;
    }
}
