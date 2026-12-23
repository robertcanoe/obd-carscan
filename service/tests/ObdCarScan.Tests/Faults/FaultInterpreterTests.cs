using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Faults;

/// <summary>T-203, T-204 y T-208: lo que se puede decir de una avería, y lo que no.</summary>
public sealed class FaultInterpreterTests
{
    /// <summary>Detalle de la 4CE0 con la estructura de la DDE del perfil de prueba y código P 0x2002.</summary>
    internal static readonly byte[] FilterDetail =
    [
        0x57, 0x01, 0x4C, 0xE0, 0xE1, 0x00, 0x20, 0x02, 0x03, 0x28,
        0x5B, 0x1A, 0x06, 0x40, 0x7C, 0x02, 0x62,
    ];

    private readonly FaultInterpreter _interpreter = new(DemoProfile.Store, Translations.Embedded, KnowledgeBase.Embedded);

    [Fact]
    public void El_codigo_P_de_la_DDE_no_se_muestra_hasta_validarlo()
    {
        var (module, fault) = EngineFault();

        var before = _interpreter.Describe(module, fault, engineCodesValidated: false);
        Assert.True(before.Withheld);
        Assert.Null(before.PCode);

        var after = _interpreter.Describe(module, fault, engineCodesValidated: true);
        Assert.False(after.Withheld);
        Assert.Equal("P2002", after.PCode!.Code);
        // La tabla repite el código delante del texto; aquí ya va aparte.
        Assert.DoesNotContain("P2002", after.PCode.Text.Original, StringComparison.Ordinal);
    }

    [Fact]
    public void Muestra_kilometraje_frecuencia_y_datos_con_unidades()
    {
        var (module, fault) = EngineFault();

        var description = _interpreter.Describe(module, fault, engineCodesValidated: false);

        Assert.Equal("Prueba: sistema del filtro de partículas", description.Original);
        Assert.Equal("Prueba: sistema del filtro de partículas: Prueba: regeneración de protección activada", description.Title);
        Assert.True(description.TitleUntranslated);
        Assert.Equal(3, description.Frequency);
        Assert.Equal(SeverityLevel.High, description.Severity.Level);
        var record = Assert.Single(description.Records);
        Assert.Equal(186_576, record.MileageKm);
        Assert.Equal([800.0, 84.0, 305.0], record.Values.Select(v => v.Value!.Value));
        Assert.Equal(["rpm", "°C", "bar"], record.Values.Select(v => v.Unit));
        // Los textos de prueba no coinciden con la huella de las traducciones reales: no se inventan.
        Assert.Null(description.Translation);
        Assert.Equal("Prueba régimen", record.Values[0].Name);
    }

    [Fact]
    public void Un_codigo_que_la_variante_no_describe_no_lleva_ficha()
    {
        var (module, fault) = EngineFault();
        // Hay ficha para la 4530, pero el perfil de prueba no tiene ese código: no se supone qué significa.
        Assert.NotNull(KnowledgeBase.Embedded.Find(module.Sgbd!, 0x4530));

        var description = _interpreter.Describe(module, fault with { Code = 0x4530, Detail = null }, false);

        Assert.Null(description.Original);
        Assert.Equal("Código sin texto", description.Title);
        Assert.Null(description.Knowledge);
    }

    [Fact]
    public void Las_fichas_propias_dicen_de_donde_salen()
    {
        var (module, fault) = EngineFault();

        var card = _interpreter.Describe(module, fault, false).Knowledge!;

        Assert.Equal("Filtro de partículas demasiado cargado", card.Title);
        Assert.Contains("No contrastada", card.Source, StringComparison.Ordinal);
        Assert.Equal(new DateOnly(2026, 12, 22), card.Date);
        Assert.Equal("Sin revisión humana", card.Reviewer);
    }

    [Fact]
    public void Una_variante_inmadura_solo_se_muestra_en_bruto()
    {
        var (module, fault) = EngineFault();

        var description = _interpreter.Describe(module with { Immature = true }, fault, true);

        Assert.Null(description.Original);
        Assert.Null(description.Translation);
        Assert.Null(description.Symptom);
        Assert.Empty(description.PossibleCauses);
        Assert.Null(description.Knowledge);
        Assert.Null(description.PCode);
        Assert.Empty(description.Records);
        Assert.Null(description.Frequency);
    }

    internal static (ModuleScan, ScannedFault) EngineFault()
    {
        var variant = DemoProfile.Variant("d71n47c0");
        var fault = new ScannedFault(0x4CE0, 0xE1)
        {
            Detail = FaultDetail.Decode(FilterDetail, variant),
            RawDetail = FilterDetail,
        };
        return (new ModuleScan(0x12) { Sgbd = "d71n47c0", Faults = [fault] }, fault);
    }
}
