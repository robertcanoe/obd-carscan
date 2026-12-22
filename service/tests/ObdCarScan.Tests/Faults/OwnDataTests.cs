using System.Text.RegularExpressions;
using ObdCarScan.Diagnostics.Faults;

namespace ObdCarScan.Tests.Faults;

/// <summary>Los datos propios incluidos en el binario: traducciones (T-204) y fichas (T-208).</summary>
public sealed partial class OwnDataTests
{
    private static readonly Translations.File Engine = File("d71n47c0");

    [Fact]
    public void La_DDE_del_coche_tiene_todos_sus_textos_en_espanol()
    {
        Assert.Equal(772, Engine.Faults.Count);
        Assert.Equal(427, Engine.Types!.Count);
        Assert.Equal(14, Engine.Symptoms.Count);
        Assert.Equal(290, Engine.Environment.Count);
        Assert.Equal(7, Engine.Extended!.Count);
        // De los 1.055 parámetros en vivo, 50 no tienen en las tablas más descripción que su propio nombre.
        Assert.Equal(1005, Engine.Parameters!.Count);
    }

    [Fact]
    public void Las_centralitas_posibles_del_coche_tienen_traduccion_y_ninguna_figura_como_revisada()
    {
        Assert.Equal(
        [
            "cas", "ccc_60", "cccg60", "cicr", "d70n47a0", "d70n47b0", "d71n47b0", "d71n47c0", "d71n47d0", "dsc_87",
            "ekpm60_2", "ekpm60_3", "eps_90", "frm_70", "frm_87", "fzd_87", "gs19b", "gs19d", "ihka87", "jbbf70",
            "jbbf87", "komb87", "mrs5", "pdc_87", "rad1", "rad12r", "rad2", "rad2_gw", "rls_87", "t_pcod", "ulf2_hi",
        ],
            Translations.Embedded.Files.Select(f => f.Sgbd).Order(StringComparer.Ordinal));
        // Nadie las ha revisado: la interfaz lo dice en cada texto.
        Assert.All(Translations.Embedded.Files, f => Assert.Equal("automatic", f.Review));
    }

    [Fact]
    public void Cada_traduccion_esta_en_espanol_y_guarda_la_huella_de_su_original()
    {
        var problems = Translations.Embedded.Files
            .SelectMany(f => Entries(f).Select(e => (f.Sgbd, e.Section, e.Key, e.Value)))
            .Where(e => e.Value.Length != 2 || !Digest().IsMatch(e.Value[0]) || !LooksSpanish(e.Value[1]))
            .Select(e => $"{e.Sgbd} {e.Section} {e.Key}: {string.Join(" ", e.Value)}");

        Assert.Empty(problems);
    }

    /// <summary>Los códigos P que comparten el tipo de fallo tienen que acabar igual, y los de un cilindro, nombrarlo.</summary>
    [Theory]
    [InlineData("P0299", "Turbo (banco 1): presión demasiado baja")]
    [InlineData("P0087", "Raíl o sistema de inyección (banco 1): presión demasiado baja")]
    [InlineData("P0401", "EGR (banco 1): caudal demasiado bajo detectado")]
    [InlineData("P2002", "Filtro de partículas (banco 1): rendimiento por debajo del límite")]
    [InlineData("P0671", "Calentador del cilindro 1, circuito: fallo de funcionamiento o cable cortado")]
    [InlineData("P0335", "Sensor del cigüeñal, circuito (banco 1): fallo de funcionamiento")]
    [InlineData("U0121", "Se ha perdido la comunicación con: centralita del ABS")]
    public void Los_codigos_P_de_un_diesel_estan_en_espanol(string code, string expected)
    {
        var pcodes = File("t_pcod").Pcodes!;

        Assert.Equal(1432, pcodes.Count);
        Assert.Equal(expected, pcodes[code][1]);
    }

    [Fact]
    public void Una_traduccion_de_otro_texto_no_se_usa()
    {
        var digest = Translations.Digest("Text");
        var translations = new Translations(
        [
            new Translations.File("x", "es", "automatic", new() { ["4CE0"] = [digest, "Texto"] }, [], []),
        ]);

        Assert.Equal(new Translation("Texto", "automatic"), translations.Fault("x", 0x4CE0, "Text"));
        Assert.Null(translations.Fault("x", 0x4CE0, "Text changed"));
        Assert.Null(translations.Fault("x", 0x4CE1, "Text"));
        Assert.Null(translations.Fault("y", 0x4CE0, "Text"));
        Assert.Null(translations.Fault("x", 0x4CE0, null));
    }

    [Theory]
    [InlineData("turbo")]
    [InlineData("filtro de partículas")]
    [InlineData("EGR")]
    [InlineData("mariposas")]
    [InlineData("calentador")]
    [InlineData("raíl")]
    [InlineData("inyector")]
    public void Hay_fichas_de_los_temas_prioritarios(string topic)
    {
        var cards = Cards();

        Assert.True(cards.Count >= 25, $"Solo hay {cards.Count} fichas.");
        Assert.Contains(cards, c => c.Title.Contains(topic, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Cada_ficha_dice_de_donde_sale_y_que_nadie_la_ha_revisado()
    {
        Assert.All(Cards(), c =>
        {
            Assert.Contains("No contrastada con documentación de BMW", c.Source);
            Assert.Equal("Sin revisión humana", c.Reviewer);
            Assert.NotEmpty(c.Causes);
            Assert.NotEmpty(c.Checks);
            // Los valores que propone mirar existen y tienen nombre en español.
            Assert.All(c.Live, name => Assert.Contains(name, Engine.Parameters!.Keys));
        });
    }

    /// <summary>
    /// Averías con causas contrarias en las tablas de BMW. Compartían ficha, y la de «presión demasiado alta»
    /// mandaba buscar fugas.
    /// </summary>
    [Theory]
    [InlineData(0x4530, 0x4521)] // presión del turbo: baja y alta
    [InlineData(0x429A, 0x428B)]
    [InlineData(0x4165, 0x4166)] // filtro de partículas: obstruido y ausente
    [InlineData(0x480A, 0x4C5E)]
    [InlineData(0x4665, 0x4666)] // todavía se puede regenerar, y ya no
    [InlineData(0x4501, 0x4507)] // masa de aire: alta y baja
    [InlineData(0x4B82, 0x4B81)] // recirculación: poca y mucha
    [InlineData(0x3FF0, 0x3FF1)] // caudalímetro: mide de menos y de más
    [InlineData(0x3FE1, 0x3FE0)]
    [InlineData(0x4BC0, 0x4BC1)]
    [InlineData(0x4BB5, 0x4BB6)]
    [InlineData(0x4933, 0x4932)]
    [InlineData(0x4560, 0x4580)] // presión del raíl: baja y alta
    [InlineData(0x4590, 0x45A0)]
    [InlineData(0x4600, 0x4620)]
    [InlineData(0x4630, 0x4640)]
    [InlineData(0x3EBA, 0x3ECA)]
    [InlineData(0x3EF0, 0x3EE0)] // el motor no se calienta, y el sensor no mide
    [InlineData(0x4330, 0x42E2)] // válvula averiada, y cambio pedido por un equipo de diagnóstico
    public void Averias_de_sentido_contrario_no_comparten_ficha(int one, int other)
    {
        var first = KnowledgeBase.Embedded.Find("d71n47c0", (ushort)one);
        var second = KnowledgeBase.Embedded.Find("d71n47c0", (ushort)other);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first.Title, second.Title);
    }

    [Fact]
    public void Una_ficha_vale_para_todas_sus_variantes_porque_el_codigo_significa_lo_mismo()
    {
        // La huella del título en alemán es la misma en las tres variantes que comparten fichas.
        var different = KnowledgeBase.Embedded.Covered
            .Select(k => (k.Sgbd, Code: k.Code.ToString("X4")))
            .Where(k => File(k.Sgbd).Faults.TryGetValue(k.Code, out var entry)
                && entry[0] != Engine.Faults[k.Code][0])
            .Select(k => $"{k.Sgbd} {k.Code}");

        Assert.Empty(different);
        // Los códigos que BMW marca como «no se usa» no llevan ficha.
        Assert.Null(KnowledgeBase.Embedded.Find("d71n47c0", 0x4360));
    }

    private static Translations.File File(string sgbd) => Translations.Embedded.Files.Single(f => f.Sgbd == sgbd);

    private static List<KnowledgeCard> Cards() =>
    [
        .. KnowledgeBase.Embedded.Covered
            .Select(key => KnowledgeBase.Embedded.Find(key.Sgbd, key.Code)!)
            .Distinct(),
    ];

    private static IEnumerable<(string Section, string Key, string[] Value)> Entries(Translations.File file) =>
        new (string Name, Dictionary<string, string[]>? Table)[]
        {
            (nameof(file.Faults), file.Faults), (nameof(file.Symptoms), file.Symptoms),
            (nameof(file.Environment), file.Environment), (nameof(file.Parameters), file.Parameters),
            (nameof(file.Types), file.Types), (nameof(file.Extended), file.Extended),
            (nameof(file.Values), file.Values), (nameof(file.Info), file.Info), (nameof(file.Pcodes), file.Pcodes),
        }.SelectMany(t => (t.Table ?? []).Select(e => (t.Name, e.Key, e.Value)));

    /// <summary>Sin letras ni palabras alemanas, y escrita como un texto que se enseña tal cual.</summary>
    private static bool LooksSpanish(string text) =>
        text.Length > 0 && text == text.Trim() && !text.Contains("  ") && !char.IsLower(text[0])
        && text.Count(c => c == '(') == text.Count(c => c == ')')
        && !German().IsMatch(text);

    [GeneratedRegex("^[0-9a-f]{8}$")]
    private static partial Regex Digest();

    /// <summary>La «ü» solo vale en «güe» y «güi».</summary>
    [GeneratedRegex(
        @"[äöß]|ü(?![ei])|\b(und|oder|nicht|kein|keine|fehlt|fehler|defekt|unplausibel|spannung|kurzschluss|unterbrechung|botschaft|steuergerät|steuergeraet|druck|drehzahl|temperatur|masse|leitung|klemme|links|rechts|vorne|hinten|zu hoch|zu niedrig)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex German();
}
