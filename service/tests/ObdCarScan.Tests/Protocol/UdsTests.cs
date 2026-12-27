using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Protocol;

/// <summary>Lo que contesta un serie F. Las formas son las que se ven en una grabación; los datos, inventados.</summary>
public sealed class UdsTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    [Fact]
    public void La_identificacion_solo_trae_el_indice_de_la_variante()
    {
        var identity = Diagnostics.Protocol.Identification.DecodeUds(Hex("62 F1 50 0F 17 40"));

        Assert.Equal(0x0F1740, identity.VariantIndex);
        Assert.Null(identity.PartNumber);
        Assert.Null(identity.Supplier);
        Assert.Throws<DecodeException>(() => Diagnostics.Protocol.Identification.DecodeUds(Hex("62 F1 50 0F 17")));
        Assert.Throws<DecodeException>(() => Diagnostics.Protocol.Identification.DecodeUds(Hex("62 F1 90 0F 17 40")));
    }

    [Fact]
    public void Las_averias_tienen_codigos_de_tres_bytes_y_no_se_dice_cuantas_son()
    {
        var faults = FaultList.DecodeUdsFaults(Hex("59 02 FF 24 20 00 2F 80 40 2F 28"));

        Assert.Equal([0x242000, 0x80402F], faults.Select(f => f.Code));
        Assert.Equal([FaultPresence.Active, FaultPresence.Stored], faults.Select(f => f.Status.Presence));
        Assert.Empty(FaultList.DecodeUdsFaults(Hex("59 02 FF")));
        Assert.Equal(0x100001, Assert.Single(FaultList.DecodeUdsInfoMemory(Hex("62 20 00 10 00 01 28"))).Code);
        // Una entrada cortada no se da por buena, ni una lista de otra cosa.
        Assert.Throws<DecodeException>(() => FaultList.DecodeUdsFaults(Hex("59 02 FF 24 20 00")));
        Assert.Throws<DecodeException>(() => FaultList.DecodeUdsFaults(Hex("59 06 FF")));
        Assert.Throws<DecodeException>(() => FaultList.DecodeUdsInfoMemory(Hex("62 20 01")));
    }

    /// <summary>ISO 14229: 1 falla ahora, 4 pendiente, 8 confirmada, 40 sin comprobar en este ciclo, 80 pide un testigo.</summary>
    [Theory]
    [InlineData(0x2F, FaultPresence.Active, false)]
    [InlineData(0xAF, FaultPresence.Active, true)]
    [InlineData(0x27, FaultPresence.Pending, false)]
    [InlineData(0x28, FaultPresence.Stored, false)]
    [InlineData(0x68, FaultPresence.Stored, false)]
    // Fallaba, pero en este ciclo de contacto aún no se ha comprobado: no consta que siga.
    [InlineData(0x6D, FaultPresence.Stored, false)]
    [InlineData(0x50, FaultPresence.NotOccurred, false)]
    public void El_estado_se_lee_con_los_bits_de_su_generacion(byte raw, FaultPresence presence, bool lamp)
    {
        var status = new FaultStatus(raw, DiagnosticProtocol.Uds);

        Assert.Equal(presence, status.Presence);
        Assert.Equal(lamp, status.WarningLamp);
        Assert.Equal((raw & 0x40) != 0, status.TestNotCompleted);
        // El síntoma va en el propio código: los bits bajos no lo son.
        Assert.Equal(0, status.Symptom);
    }

    [Fact]
    public void El_detalle_trae_cada_vez_que_se_guardo_y_los_contadores()
    {
        var snapshot = Hex("""
            59 04 24 20 00 2F
            01 03 17 00 02 40 00 17 31 02 59 55 0E 74
            02 04 17 00 02 42 FE 17 01 05 E4 DB C8 17 31 01 52 05 7D
            """.ReplaceLineEndings(""));
        var counters = Hex("59 06 24 20 00 28 01 00 02 06 03 02");

        var detail = UdsFaultDetail.Decode(0x242000, snapshot, counters, DemoProfile.Variant("d72n47a0"));

        Assert.Equal(6, detail.Frequency);
        Assert.Equal(2, detail.Counter);
        // Vale el último estado y lo último que pide.
        Assert.Equal(0x28, detail.Status.Raw);
        Assert.Equal(1, detail.Urgency);
        Assert.Equal([147_456, 148_222], detail.Records.Select(r => r.MileageKm!.Value));
        Assert.Equal(1850, Assert.Single(detail.Records[0].Values).Value);
        Assert.Equal(85, Assert.Single(detail.Records[1].Values).Value);
        Assert.All(detail.Records, r => Assert.False(r.Incomplete));
    }

    [Fact]
    public void Un_dato_que_las_tablas_no_describen_corta_el_registro_y_se_dice()
    {
        // 4F00 ocupa tres bytes y no es un número; de 4F01 no se sabe cuánto ocupa: lo que sigue no se puede separar.
        var snapshot = Hex("59 04 24 20 00 2F 01 04 17 00 02 40 00 4F 00 AA BB CC 4F 01 11 22 52 05 7D");

        var record = Assert.Single(UdsFaultDetail.Decode(0x242000, snapshot, null, DemoProfile.Variant("d72n47a0")).Records);

        Assert.True(record.Incomplete);
        Assert.Equal(147_456, record.MileageKm);
        Assert.Empty(record.Values);
    }

    [Fact]
    public void Un_kilometraje_no_disponible_no_se_inventa()
    {
        var detail = UdsFaultDetail.Decode(0x242000, Hex("59 04 24 20 00 2F 01 01 17 00 FF FF FF"), null, DemoProfile.Variant("d72n47a0"));

        Assert.Null(Assert.Single(detail.Records).MileageKm);
        Assert.Null(detail.Frequency);
    }

    [Theory]
    [InlineData("59 04 24 20 01 2F 01 01 17 00 02 40 00", null)] // de otra avería
    [InlineData("59 04 24 20 00 2F 01 02 17 00 02 40 00", null)] // dice dos datos y trae uno
    [InlineData("59 04 24 20 00 2F 01 01 17 00 02 40", null)] // cortado
    [InlineData(null, "59 06 24 20 00 2F 02")] // contador sin valor
    [InlineData(null, "59 06 24 20 00 2F 09 01")] // contador que nadie describe
    [InlineData(null, null)]
    public void Un_detalle_que_no_cuadra_es_un_error(string? snapshot, string? counters) =>
        Assert.Throws<DecodeException>(() => UdsFaultDetail.Decode(0x242000, snapshot is null ? null : Hex(snapshot),
            counters is null ? null : Hex(counters), DemoProfile.Variant("d72n47a0")));

    [Fact]
    public void Un_valor_en_vivo_repite_su_identificador_y_trae_justo_lo_que_ocupa()
    {
        var rpm = DemoProfile.Variant("d72n47a0").Parameter("INMOT")!;
        Assert.Equal(0x5955, rpm.Id);

        Assert.Equal(850, LiveData.DecodeUds(Hex("62 59 55 06 A4"), rpm).Value);
        Assert.Throws<DecodeException>(() => LiveData.DecodeUds(Hex("62 59 56 06 A4"), rpm));
        Assert.Throws<DecodeException>(() => LiveData.DecodeUds(Hex("62 59 55 06"), rpm));
        Assert.Throws<DecodeException>(() => LiveData.DecodeUds(Hex("62 59 55 06 A4 00"), rpm));
    }

    [Fact]
    public void El_bastidor_son_diecisiete_letras_y_cifras()
    {
        var text = "VINDEPRUEBA000002"u8.ToArray();

        Assert.Equal("VINDEPRUEBA000002", Vin.DecodeUds([0x62, 0xF1, 0x90, .. text]));
        Assert.Throws<DecodeException>(() => Vin.DecodeUds([0x62, 0xF1, 0x90, .. text[..16]]));
        Assert.Throws<DecodeException>(() => Vin.DecodeUds([0x62, 0x10, 0x10, .. text]));
    }

    /// <summary>Una respuesta rezagada del mismo servicio no se toma por la de ahora.</summary>
    [Theory]
    [InlineData("22 59 55", "62 59 55 06 A4", true)]
    [InlineData("22 59 55", "62 52 0D 00", false)]
    [InlineData("19 02 0C", "59 02 FF", true)]
    [InlineData("19 02 0C", "59 06 24 20 00 2F", false)]
    [InlineData("19 04 24 20 00 FF", "59 04 24 20 00 2F", true)]
    [InlineData("19 04 24 20 00 FF", "59 04 24 E2 00 28", false)]
    [InlineData("19 06 24 20 00 FF", "59 04 24 20 00 2F", false)]
    [InlineData("22 F1 50", "62 F1 50 0F 17 40", true)]
    [InlineData("22 F1 50", "62 F1 90 41", false)]
    public void Cada_respuesta_es_de_su_pregunta(string request, string response, bool own) =>
        Assert.Equal(own, Answers.IsAnswerTo(Hex(request), Hex(response)));
}
