using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Faults;

/// <summary>El síntoma y la causa concreta salen del estado y de las tablas de BMW, no de otro byte.</summary>
public sealed class FaultSymptomTests
{
    private readonly FaultInterpreter _interpreter = new(DemoProfile.Store, Translations.Embedded, KnowledgeBase.Embedded);

    [Theory]
    [InlineData(0x60, 0, "Prueba: sin síntoma")]
    [InlineData(0x61, 1, "Prueba: señal alta")]
    [InlineData(0x22, 2, "Prueba: señal baja")]
    [InlineData(0xE4, 4, "Prueba: sin señal")]
    [InlineData(0x38, 8, "Prueba: señal no plausible")]
    public void El_sintoma_son_los_cuatro_bits_bajos_del_estado(int status, int symptom, string text)
    {
        var jbe = DemoProfile.Variant("jbbf87");

        var read = FaultSymptoms.Read(jbe, 0xA6D1, new FaultStatus((byte)status));

        Assert.Equal((symptom, text, false), (read!.Key, read.Text, read.Specific));
    }

    [Fact]
    public void Una_combinacion_que_BMW_no_describe_no_se_aproxima() =>
        Assert.Null(FaultSymptoms.Read(DemoProfile.Variant("jbbf87"), 0xA6D1, new FaultStatus(0x63)));

    /// <summary>
    /// Regresión: el detalle de la JBE grabado en un E90 trae el estado 61 y después un byte 00. Antes se tomaba ese
    /// 00 como síntoma y salía «sin síntoma», cuando el estado dice «por encima del límite».
    /// </summary>
    [Fact]
    public void El_byte_de_tipo_ampliado_no_se_toma_por_el_sintoma()
    {
        byte[] recorded = [0x57, 0x01, 0xA6, 0xD1, 0x61, 0x00, 0xFF, 0x28, 0x5A, 0x23, 0x01, 0x80, 0x01, 0xF3];
        var fault = new ScannedFault(0xA6D1, 0x61)
        {
            Detail = FaultDetail.Decode(recorded, DemoProfile.Variant("jbbf70")),
            RawDetail = recorded,
        };
        var module = new ModuleScan(0x00) { Sgbd = "jbbf70", Faults = [fault] };

        var description = _interpreter.Describe(module, fault, engineCodesValidated: false);

        Assert.Equal("Prueba: señal alta", description.Symptom!.Text);
        Assert.False(description.Symptom.Specific);
        Assert.Empty(description.Extended);
    }

    [Fact]
    public void Dos_codigos_con_el_mismo_sitio_y_causas_opuestas_no_se_llaman_igual()
    {
        var clogged = Describe("d71n47c0", 0x12, 0x4165, 0x21);
        var missing = Describe("d71n47c0", 0x12, 0x4166, 0x21);

        Assert.Equal(clogged.Original, missing.Original);
        Assert.Equal("Prueba: filtro obstruido", clogged.Symptom!.Text);
        Assert.Equal("Prueba: filtro ausente", missing.Symptom!.Text);
        Assert.True(clogged.Symptom.Specific);
        Assert.NotEqual(clogged.Title, missing.Title);
        Assert.EndsWith("Prueba: filtro obstruido", clogged.Title, StringComparison.Ordinal);
    }

    /// <summary>
    /// La DDE usa el bit de «por encima del límite» para todas sus causas, también para «presión demasiado baja»:
    /// el texto genérico la contradiría.
    /// </summary>
    [Fact]
    public void Con_causa_propia_no_se_ensena_el_sintoma_generico()
    {
        var known = Describe("d71n47c0", 0x12, 0x4521, 0x62);
        Assert.Equal("Prueba: presión < consigna", known.Symptom!.Text);

        var silent = Describe("d71n47c0", 0x12, 0x4521, 0x60);
        Assert.Null(silent.Symptom);
        Assert.Equal(["Prueba: presión > consigna", "Prueba: presión < consigna"], silent.PossibleCauses.Select(c => c.Text));
        Assert.Equal("Prueba: regulación de la presión de carga", silent.Title);
    }

    [Theory]
    [InlineData(1, "Prueba: fallo interno")]
    [InlineData(2, "Prueba: bloqueo")]
    [InlineData(4, "Prueba: no contesta")]
    [InlineData(8, "Prueba: paso erróneo")]
    public void Las_columnas_de_la_tabla_se_buscan_por_nombre(int bit, string text) =>
        // En la IHKA van en otro orden que en la DDE: PLAUS, SIG, MIN, MAX.
        Assert.Equal(text, FaultSymptoms.Read(DemoProfile.Variant("ihka87"), 0x9C48, new FaultStatus((byte)(0x60 | bit)))!.Text);

    [Theory]
    [InlineData(0x00, new[] { "Prueba: sin entrada en la memoria paralela", "Prueba: no borrada antes" })]
    [InlineData(0x11, new[] { "Prueba: con entrada en la memoria paralela", "Prueba: borrada antes con un equipo" })]
    // 0011: ninguna máscara del primer grupo coincide y no se elige la más parecida.
    [InlineData(0x03, new[] { "Prueba: no borrada antes" })]
    public void El_tipo_ampliado_se_lee_por_grupos_de_bits(int value, string[] expected) =>
        Assert.Equal(expected, FaultSymptoms.Extended(DemoProfile.Variant("d71n47c0"), (byte)value).Select(t => t.Text));

    [Fact]
    public void El_tipo_ampliado_sin_tabla_no_se_interpreta() =>
        Assert.Empty(FaultSymptoms.Extended(DemoProfile.Variant("jbbf87"), 0x11));

    [Fact]
    public void El_titulo_une_sitio_y_causa_en_espanol()
    {
        var variant = DemoProfile.Variant("d71n47c0");
        var translations = new Translations(
        [
            new Translations.File("d71n47c0", "es", "automatic",
                new() { ["4165"] = [Translations.Digest(variant.FaultTexts[0x4165]), "Filtro de partículas"] }, [], [],
                Types: new() { ["1006"] = [Translations.Digest(variant.TypeTexts[0x1006]), "Resistencia demasiado alta"] }),
        ]);
        var fault = new ScannedFault(0x4165, 0x21);
        var description = new FaultInterpreter(DemoProfile.Store, translations, KnowledgeBase.Embedded)
            .Describe(new ModuleScan(0x12) { Sgbd = "d71n47c0", Faults = [fault] }, fault, false);

        Assert.Equal("Filtro de partículas: resistencia demasiado alta", description.Title);
        Assert.False(description.TitleUntranslated);
    }

    private FaultDescription Describe(string sgbd, byte address, ushort code, byte status)
    {
        var fault = new ScannedFault(code, status);
        return _interpreter.Describe(new ModuleScan(address) { Sgbd = sgbd, Faults = [fault] }, fault, false);
    }
}
