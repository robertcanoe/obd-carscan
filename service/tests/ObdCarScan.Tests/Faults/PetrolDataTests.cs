using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Tests.Faults;

/// <summary>Los textos y las fichas propias de un motor de gasolina leído por la norma OBD-II.</summary>
public sealed class PetrolDataTests
{
    private static VariantData Engine => ObdTables.Instance.Variant(ObdTables.EngineVariant)!;

    private static string Text(string code) => Engine.FaultTexts[ObdCode.Parse(code)!.Value];

    private static KnowledgeCard? Card(string code) => KnowledgeBase.Embedded.Find(ObdTables.EngineVariant, ObdCode.Parse(code)!.Value);

    [Fact]
    public void Solo_hay_codigos_de_la_norma_y_ninguno_habla_de_BMW()
    {
        Assert.True(Engine.FaultTexts.Count > 1600, $"Solo hay {Engine.FaultTexts.Count}.");
        Assert.All(Engine.FaultTexts, entry =>
        {
            var code = ObdCode.Format(entry.Key);
            Assert.True(ObdCode.IsStandard(entry.Key), code);
            Assert.False(char.IsLower(entry.Value[0]) || entry.Value.EndsWith('.') || entry.Value != entry.Value.Trim(), code);
            Assert.DoesNotContain("EWS", entry.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("BMW", entry.Value, StringComparison.Ordinal);
            Assert.DoesNotContain("DDE", entry.Value, StringComparison.Ordinal);
        });
    }

    /// <summary>Contrastados uno a uno con una lista pública independiente.</summary>
    [Theory]
    [InlineData("P0171", "Mezcla demasiado pobre (banco 1)")]
    [InlineData("P0172", "Mezcla demasiado rica (banco 1)")]
    [InlineData("P0300", "Fallos de encendido en varios cilindros o al azar")]
    [InlineData("P0304", "Fallos de encendido en el cilindro 4")]
    [InlineData("P0442", "Vapores del depósito (EVAP): fuga pequeña detectada")]
    [InlineData("P0455", "Vapores del depósito (EVAP): fuga grande detectada")]
    [InlineData("P0562", "Tensión del sistema: baja")]
    [InlineData("P0563", "Tensión del sistema: alta")]
    [InlineData("P2181", "Sistema de refrigeración: mal rendimiento")]
    // La serie sigue en decimal: P007A es otra cosa.
    [InlineData("P0080", "Electroválvula de mando de las válvulas de escape, circuito (banco 1): señal alta")]
    [InlineData("P2310", "Bobina de encendido 4 (bobina D), circuito primario: señal alta")]
    // Aquí la redacción de BMW no dice lo que fija la norma.
    [InlineData("P0011", "Árbol de levas de admisión (banco 1): demasiado adelantado o con mal rendimiento")]
    [InlineData("P0012", "Árbol de levas de admisión (banco 1): demasiado retrasado")]
    [InlineData("P0649", "Testigo del control de velocidad, circuito: fallo de funcionamiento")]
    [InlineData("U0044", "Bus de comunicación del vehículo B (-): señal alta")]
    // Y estos, que ya estaban para los BMW, significan lo mismo en cualquier marca.
    [InlineData("P0299", "Turbo (banco 1): presión demasiado baja")]
    [InlineData("P0420", "Catalizador (banco 1): rendimiento por debajo del límite")]
    [InlineData("U0121", "Se ha perdido la comunicación con: centralita del ABS")]
    public void Cada_codigo_dice_lo_que_fija_la_norma(string code, string expected) => Assert.Equal(expected, Text(code));

    [Fact]
    public void Lo_corregido_para_el_Skoda_no_cambia_los_BMW() =>
        // Ahí el texto traduce lo que dice la tabla de BMW.
        Assert.NotEqual(Text("P0011"), Translations.Embedded.StandardCodes.Single(c => c.Key == "P0011").Value);

    [Fact]
    public void Cada_ficha_dice_de_donde_sale_y_propone_mirar_valores_que_existen()
    {
        var covered = KnowledgeBase.Embedded.Covered.Where(k => k.Sgbd == ObdTables.EngineVariant).ToList();
        var cards = covered.Select(k => KnowledgeBase.Embedded.Find(k.Sgbd, k.Code)!).Distinct().ToList();

        Assert.Equal(34, cards.Count);
        Assert.All(covered, k => Assert.Contains(k.Code, Engine.FaultTexts.Keys));
        Assert.All(cards, c =>
        {
            Assert.Contains("No contrastada con documentación del fabricante", c.Source, StringComparison.Ordinal);
            Assert.Equal("Sin revisión humana", c.Reviewer);
            Assert.NotEmpty(c.Causes);
            Assert.NotEmpty(c.Checks);
            Assert.All(c.Live, name => Assert.NotNull(Engine.Parameter(name)));
            // La aplicación no borra nada: ninguna ficha puede mandarlo.
            Assert.DoesNotContain(c.Causes.Concat(c.Checks), t => t.Contains("borra", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Theory]
    [InlineData("P0171", "P0172")]
    [InlineData("P0299", "P0234")]
    [InlineData("P0087", "P0088")]
    [InlineData("P0128", "P0217")]
    [InlineData("P0562", "P0563")]
    [InlineData("P0131", "P0137")]
    public void Averias_de_sentido_contrario_no_comparten_ficha(string one, string other)
    {
        Assert.NotNull(Card(one));
        Assert.NotNull(Card(other));
        Assert.NotEqual(Card(one)!.Title, Card(other)!.Title);
    }

    /// <summary>De qué habla el texto de cada código y de qué habla su ficha tiene que ser lo mismo.</summary>
    [Theory]
    [InlineData("P0302", "^Fallos de encendido")]
    [InlineData("P0351", "^(Bobina de encendido)")]
    [InlineData("P0171", "pobre")]
    [InlineData("P0172", "rica")]
    [InlineData("P0133", "^Sonda lambda.*antes del catalizador")]
    [InlineData("P0139", "^Sonda lambda.*después del catalizador")]
    [InlineData("P0420", "^Catalizador")]
    [InlineData("P0299", "presión")]
    [InlineData("P0087", "presión demasiado baja")]
    [InlineData("P0088", "presión demasiado alta")]
    [InlineData("P0201", "^Inyector")]
    [InlineData("P0325", "picado")]
    [InlineData("P0335", "cigüeñal|árbol de levas")]
    [InlineData("P0016", "no concuerda|cigüeñal respecto")]
    [InlineData("P0442", "vapores del depósito")]
    [InlineData("P0115", "temperatura del refrigerante")]
    [InlineData("P0121", "mariposa")]
    [InlineData("P2122", "pedal del acelerador")]
    [InlineData("P0562", "^Tensión del sistema")]
    [InlineData("P0520", "presión de aceite")]
    [InlineData("P0606", "^Centralita")]
    [InlineData("U0100", "comunicación|Bus|Datos no válidos")]
    public void Todos_los_codigos_de_una_ficha_hablan_de_lo_mismo(string code, string expected)
    {
        var card = Card(code)!;
        var texts = KnowledgeBase.Embedded.Covered
            .Where(k => k.Sgbd == ObdTables.EngineVariant && KnowledgeBase.Embedded.Find(k.Sgbd, k.Code) == card)
            .Select(k => Engine.FaultTexts[k.Code]);

        Assert.All(texts, t => Assert.Matches($"(?i){expected}", t));
    }

    [Fact]
    public void Lo_que_no_se_sabe_se_dice()
    {
        var interpreter = new FaultInterpreter(ObdTables.Instance, Translations.Embedded, KnowledgeBase.Embedded);
        FaultDescription Engine(int code) => interpreter.Describe(
            new ModuleScan(0x01) { Protocol = DiagnosticProtocol.Obd, Sgbd = ObdTables.EngineVariant }, new ScannedFault(code, 0x08), false);
        FaultDescription Module(int code) => interpreter.Describe(
            new ModuleScan(0x09) { Protocol = DiagnosticProtocol.Vag, Sgbd = ObdTables.ModuleVariant }, new ScannedFault(code, 0x28), false);

        // P1xxx lo define cada marca: con el mismo número, un Ford y un Škoda no dicen lo mismo.
        Assert.Equal("Código propio del fabricante", Engine(0x1234).Title);
        Assert.Contains("cada marca", Engine(0x1234).Unnamed!.Hint, StringComparison.Ordinal);
        Assert.Null(Engine(0x0171).Unnamed);
        Assert.NotNull(Engine(0x0171).Knowledge);
        // Un número propio no se disfraza de código estándar.
        Assert.Equal("Sin descripción pública", Module(0x004A21).Title);
        Assert.Equal("U0114 00, sin descripción pública", Module(0xC11400).Title);
        Assert.Equal("B104C 29, sin descripción pública", Module(9_456_681).Title);
        Assert.Null(Module(0x9A1A15).Knowledge);
    }
}
