using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Tests.Protocol;

/// <summary>
/// Las respuestas de un coche con adaptador OBD. Las marcadas como reales salen de un registro publicado de un Audi A7 de 2014 leído
/// con un OBDLink EX; las demás son inventadas.
/// </summary>
public sealed class ObdTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    private static double Live(string parameter, string answer)
    {
        var definition = ObdValues.All.Single(p => p.Name == parameter);
        var bytes = ObdData.Values(Hex(answer), [ObdValues.Pid(definition)])[ObdValues.Pid(definition)];
        return Math.Round(ObdData.Value(definition, bytes)!.Value, 3);
    }

    [Theory]
    // Reales: al ralentí, parado y caliente.
    [InlineData("PID_0C", "41 0C 11 32", 1100.5)]
    [InlineData("PID_05", "41 05 59", 49)]
    [InlineData("PID_0D", "41 0D 00", 0)]
    [InlineData("PID_04", "41 04 2D", 17.647)]
    [InlineData("PID_0F", "41 0F 35", 13)]
    [InlineData("PID_10", "41 10 0C 2C", 31.16)]
    [InlineData("PID_11", "41 11 D5", 83.529)]
    [InlineData("PID_1F", "41 1F 01 94", 404)]
    [InlineData("PID_31", "41 31 21 1C", 8476)]
    [InlineData("PID_33", "41 33 63", 990)]
    // Inventadas, con los ejemplos que se calculan a mano.
    [InlineData("PID_06", "41 06 80", 0)]
    [InlineData("PID_07", "41 07 FF", 99.219)]
    [InlineData("PID_0B", "41 0B 22", 340)]
    [InlineData("PID_0E", "41 0E 88", 4)]
    [InlineData("PID_23", "41 23 02 6C", 62)]
    [InlineData("PID_34_AB", "41 34 80 00 80 00", 1)]
    [InlineData("PID_34_CD", "41 34 80 00 80 00", 0)]
    [InlineData("PID_3C", "41 3C 11 94", 410)]
    [InlineData("PID_42", "41 42 37 14", 14.1)]
    [InlineData("PID_A6", "41 A6 00 0E B8 F4", 96_485.2)]
    public void Convierte_los_valores_en_vivo(string parameter, string answer, double expected) =>
        Assert.Equal(expected, Live(parameter, answer));

    [Fact]
    public void Separa_varios_valores_de_una_sola_respuesta()
    {
        // Real: régimen, temperatura y carga, en el orden en que se pidieron.
        var values = ObdData.Values(Hex("41 0C 11 12 05 5C 04 5A"), [0x0C, 0x05, 0x04]);

        Assert.Equal([0x04, 0x05, 0x0C], values.Keys.Order().Select(k => (int)k));
        Assert.Equal(Hex("11 12"), values[0x0C]);
        Assert.Equal(Hex("5A"), values[0x04]);
    }

    [Theory]
    [InlineData("41 0C 11")]
    [InlineData("41 0D 00 0C 11 12 05")]
    [InlineData("41 0C 11 12 0C 11 12")]
    [InlineData("41 0C 11 12 46 20")]
    [InlineData("7F 01 12")]
    [InlineData("41")]
    public void No_acepta_respuestas_cortadas_repetidas_o_de_otra_cosa(string answer) =>
        Assert.Throws<DecodeException>(() => ObdData.Values(Hex(answer), [0x0C, 0x05, 0x04]));

    [Fact]
    public void Lee_que_valores_tiene_el_motor()
    {
        // Real: la primera página del motor del A7 y la última, sin ninguna después.
        var first = ObdData.Supported(Hex("41 00 98 1B A0 13"), 0x00, out var more);
        Assert.Equal([0x01, 0x04, 0x05, 0x0C, 0x0D, 0x0F, 0x10, 0x11, 0x13, 0x1C, 0x1F, 0x20], first.Select(p => (int)p));
        Assert.True(more);

        ObdData.Supported(Hex("41 80 E9 22 00 00"), 0x80, out more);
        Assert.False(more);
        Assert.Throws<DecodeException>(() => ObdData.Supported(Hex("41 20 90 01 A0 15"), 0x00, out _));
    }

    [Fact]
    public void Lee_las_listas_de_averias_del_motor()
    {
        Assert.Empty(ObdData.Codes(Hex("43 00"), 0x03));
        Assert.Equal(["P0171", "P0302"], ObdData.Codes(Hex("43 02 01 71 03 02"), 0x03).Select(ObdCode.Format));
        // Relleno de la última trama.
        Assert.Equal(["U0100"], ObdData.Codes(Hex("47 01 C1 00 00 00 00"), 0x07).Select(ObdCode.Format));
        Assert.Throws<DecodeException>(() => ObdData.Codes(Hex("43 02 01 71"), 0x03));
        Assert.Throws<DecodeException>(() => ObdData.Codes(Hex("43 00 01 71"), 0x03));
        Assert.Throws<DecodeException>(() => ObdData.Codes(Hex("47 00"), 0x03));
    }

    [Theory]
    [InlineData("P0301", 0x0301, true)]
    [InlineData("P1234", 0x1234, false)]
    [InlineData("P2004", 0x2004, true)]
    [InlineData("P3100", 0x3100, false)]
    [InlineData("P3497", 0x3497, true)]
    [InlineData("C0035", 0x4035, true)]
    [InlineData("B104C", 0x904C, false)]
    [InlineData("U0121", 0xC121, true)]
    public void Escribe_los_codigos_como_en_el_taller(string text, int code, bool standard)
    {
        Assert.Equal(text, ObdCode.Format(code));
        Assert.Equal(code, ObdCode.Parse(text));
        Assert.Equal(standard, ObdCode.IsStandard(code));
    }

    [Fact]
    public void Las_centralitas_del_grupo_dan_sus_averias_por_UDS()
    {
        // Real: dos centralitas del A7 sin averías; 99 son los bits de estado que admiten.
        Assert.Empty(FaultList.DecodeUdsFaults(Hex("59 02 99"), DiagnosticProtocol.Vag));
        Assert.Empty(FaultList.DecodeUdsFaults(Hex("59 02 FF"), DiagnosticProtocol.Vag));

        var fault = Assert.Single(FaultList.DecodeUdsFaults(Hex("59 02 FF 90 4C 29 2F"), DiagnosticProtocol.Vag));
        // Como lo escribe VCDS en un escaneo publicado de un Rapid: «9456681 … B104C 29».
        Assert.Equal("9456681", CarModel.FaultCode(DiagnosticProtocol.Vag, fault.Code));
        Assert.Equal(FaultPresence.Active, fault.Status.Presence);
    }

    [Fact]
    public void Los_contadores_de_una_averia_solo_se_interpretan_si_tienen_la_forma_conocida()
    {
        var known = VagFaultDetail.Decode(0x9A1A15, Hex("59 06 9A 1A 15 2F 01 04 07 00 28 01 78 36 1A 0B 0C 0A 1E 00"))!;
        Assert.Equal((7, 40, 96_310), (known.Frequency, known.Counter, known.Records[0].MileageKm));

        // Reales: una centralita del A7 con otra forma, y dos que no guardan nada más.
        Assert.Null(VagFaultDetail.Decode(0x001017,
            Hex("59 06 00 10 17 09 01 06 FE 02 3B 02 3C 84 00 00 68 98 0A 26 77 76 76 1B 79 75 7B 17")));
        Assert.Null(VagFaultDetail.Decode(0x0016A0, Hex("59 06 00 16 A0 01")));
        // Kilómetros imposibles: la forma coincide por casualidad.
        Assert.Null(VagFaultDetail.Decode(0x9A1A15, Hex("59 06 9A 1A 15 2F 01 04 07 00 28 FF FF FF 1A 0B 0C 0A 1E 00")));
        // De otra avería.
        Assert.Throws<DecodeException>(() => VagFaultDetail.Decode(0x9A1A15, Hex("59 06 9A 1A 16 2F 01")));
    }

    [Fact]
    public void Los_textos_de_identificacion_se_quedan_sin_relleno()
    {
        // Real: la pasarela del A7.
        Assert.Equal("J533--Gateway", ObdData.UdsText(Hex("62 F1 97 4A 35 33 33 2D 2D 47 61 74 65 77 61 79"), 0x97));
        Assert.Equal("4G0907468AD", ObdData.UdsText(Hex("62 F1 87 34 47 30 39 30 37 34 36 38 41 44 20 00"), 0x87));
        Assert.Equal("", ObdData.UdsText(Hex("62 F1 97 00 00"), 0x97));
        Assert.Throws<DecodeException>(() => ObdData.UdsText(Hex("62 F1 89 30"), 0x87));
    }

    [Fact]
    public void Cada_centralita_contesta_con_el_identificador_que_le_toca()
    {
        ushort? Answer(byte address) => CarModel.Rapid.Module(address).AnswerCanId;

        // Los que se ven en el registro del A7 y en la lista pública.
        Assert.Equal<ushort?>([0x7E8, 0x7E9, 0x77D, 0x77A, 0x77E, 0x77F, 0x7B0, 0x7C1, 0x774, 0x778, 0x77C, 0x7DD],
            [Answer(0x01), Answer(0x02), Answer(0x03), Answer(0x19), Answer(0x17), Answer(0x15), Answer(0x08), Answer(0x13),
                Answer(0x10), Answer(0x09), Answer(0x44), Answer(0x5F)]);
        Assert.Null(CarModel.Rapid.Module(0x99).AnswerCanId);
    }

    [Fact]
    public void Ninguna_centralita_del_Skoda_comparte_identificador_y_en_ninguna_se_escribe()
    {
        var modules = CarModel.Rapid.Modules;
        Assert.Equal(modules.Count, modules.Select(m => m.CanId).Distinct().Count());
        Assert.All(modules, m =>
        {
            Assert.InRange(m.CanId!.Value, 0x700, 0x7E7);
            Assert.NotNull(m.NoWriteReason);
        });
        Assert.Equal([0x01, 0x03, 0x09, 0x15, 0x17, 0x19, 0x44], modules.Where(m => m.Presence == ModulePresence.Always).Select(m => (int)m.Address));
    }

    [Theory]
    [InlineData("TMBQIONHQPRUEBA03", true)]
    // Un Fabia, un Seat, un BMW y uno cortado, todos inventados.
    [InlineData("TMBQIONJQPRUEBA03", false)]
    [InlineData("VSSQIONHQPRUEBA03", false)]
    [InlineData("WBAQIO000PRUEBA03", false)]
    [InlineData("TMBQIONH", false)]
    public void Solo_vale_el_bastidor_de_un_Rapid(string vin, bool accepted)
    {
        Assert.Equal(accepted, CarModel.Rapid.Accepts(vin));
        // A los BMW los reconoce su electrónica: su bastidor no se mira.
        Assert.True(CarModel.E90.Accepts(vin));
    }

    /// <summary>Lo que se lee de cada valor cabe en los bytes que ocupa, y ningún nombre se repite.</summary>
    [Fact]
    public void La_tabla_de_valores_es_coherente()
    {
        Assert.Equal(ObdValues.All.Count, ObdValues.All.Select(p => p.Name).Distinct().Count());
        Assert.Equal(ObdValues.All.Count, ObdValues.All.Select(p => p.Description).Distinct().Count());
        Assert.All(ObdValues.All, p =>
        {
            Assert.True(p.Size > 0 && p.Position + p.Size <= ObdValues.Length(ObdValues.Pid(p)), p.Name);
            Assert.Equal(p.Unit, Units.Display(p.Unit));
        });
        Assert.All(ObdValues.FreezeFrame, pid => Assert.Contains(ObdValues.All, p => ObdValues.Pid(p) == pid));
        foreach (var name in new[] { ObdValues.Speed, ObdValues.EngineSpeed, ObdValues.Voltage, ObdValues.Odometer })
        {
            Assert.Contains(ObdValues.All, p => p.Name == name);
        }
    }

    [Theory]
    [InlineData(0x08, FaultPresence.Stored, true)]
    [InlineData(0x0C, FaultPresence.Active, true)]
    [InlineData(0x04, FaultPresence.Pending, false)]
    [InlineData(0x02, FaultPresence.Stored, false)]
    public void El_estado_de_una_averia_del_motor_sale_de_las_listas_en_las_que_esta(byte raw, FaultPresence presence, bool lamp)
    {
        var status = new FaultStatus(raw, DiagnosticProtocol.Obd);
        Assert.Equal((presence, lamp, false), (status.Presence, status.WarningLamp, status.TestNotCompleted));
    }
}
