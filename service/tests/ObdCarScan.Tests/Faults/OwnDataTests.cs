using System.Text.RegularExpressions;
using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Profile;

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

    /// <summary>Las tres DDE con las que BMW montó el N47 en el F31: por la fecha del coche puede llevar cualquiera.</summary>
    [Theory]
    [InlineData("d72n47a0", 1867, 482, 1672)]
    [InlineData("d70bx7a0", 1975, 2222, 1906)]
    [InlineData("d75bx7a0", 1992, 2239, 1890)]
    public void Las_DDE_posibles_del_F31_tienen_sus_textos_en_espanol(
        string sgbd, int faults, int environment, int parameters)
    {
        var file = File(sgbd);

        Assert.Equal(faults, file.Faults.Count);
        Assert.Equal(environment, file.Environment.Count);
        Assert.Equal(parameters, file.Parameters!.Count);
    }

    /// <summary>En la serie F la memoria de información repite textos de la de averías, y no se guardan dos veces.</summary>
    [Fact]
    public void Una_entrada_de_informacion_usa_la_traduccion_de_la_averia_con_el_mismo_texto()
    {
        var digest = Translations.Digest("Text");
        var translations = new Translations(
        [
            new Translations.File("x", "es", "automatic", new() { ["242000"] = [digest, "Texto"] }, [], [])
            {
                Info = new() { ["930AFA"] = [digest, "Aviso"] },
            },
        ]);

        Assert.Equal("Texto", translations.Info("x", 0x242000, "Text")?.Text);
        Assert.Equal("Aviso", translations.Info("x", 0x930AFA, "Text")?.Text);
        Assert.Null(translations.Info("x", 0x242000, "Text changed"));
        Assert.Null(translations.Fault("x", 0x930AFA, "Text"));
    }

    [Fact]
    public void Las_centralitas_posibles_de_los_dos_coches_tienen_traduccion_y_ninguna_figura_como_revisada()
    {
        string[] e90 =
        [
            "cas", "ccc_60", "cccg60", "cicr", "d70n47a0", "d70n47b0", "d71n47b0", "d71n47c0", "d71n47d0", "dsc_87",
            "ekpm60_2", "ekpm60_3", "eps_90", "frm_70", "frm_87", "fzd_87", "gs19b", "gs19d", "ihka87", "jbbf70",
            "jbbf87", "komb87", "mrs5", "pdc_87", "rad1", "rad12r", "rad2", "rad2_gw", "rls_87", "t_pcod", "ulf2_hi",
        ];
        string[] f31 =
        [
            "acsm4", "ahm_01", "cic", "cid_01", "cid_25", "cmedia", "d70bx7a0", "d72n47a0", "d75bx7a0", "dsc_25",
            "entry", "entrynav", "eps_20", "fem_20", "fzd_20", "fzd_f15", "gsb231", "gws2", "hkfm11", "hkl_01",
            "icm_25", "ihka20", "ihka25", "komb25", "kombrdct", "nbt", "pma_20", "rem_20", "tcb1", "zbe5_01",
            "zbe_01", "zbel20", "zgw_01",
        ];

        Assert.Equal(
            e90.Concat(f31).Order(StringComparer.Ordinal),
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
    public void Averias_de_sentido_contrario_no_comparten_ficha(int one, int other) =>
        AssertDifferentCards("d71n47c0", one, other);

    [Theory]
    [InlineData(0x244C00, 0x244D00)] // presión del turbo: baja y alta
    [InlineData(0x245C00, 0x245D00)] // filtro de partículas: obstruido y ausente
    [InlineData(0x246800, 0x246900)] // todavía se puede regenerar, y ya no
    [InlineData(0x240500, 0x240400)] // masa de aire: alta y baja
    [InlineData(0x282B00, 0x282C00)] // recirculación: poca y mucha
    [InlineData(0x24CF00, 0x24CE00)] // caudalímetro: mide de menos y de más
    [InlineData(0x254A00, 0x254B00)]
    [InlineData(0x247500, 0x247700)] // presión del raíl: baja y alta
    [InlineData(0x247000, 0x247100)]
    [InlineData(0x248500, 0x248700)]
    [InlineData(0x24E200, 0x255400)] // el motor no se calienta, y el sensor no mide
    [InlineData(0x250500, 0x271E00)] // válvula averiada, y cambio pedido por un equipo de diagnóstico
    public void Averias_de_sentido_contrario_no_comparten_ficha_en_el_F31(int one, int other)
    {
        foreach (var sgbd in TouringEngines)
        {
            AssertDifferentCards(sgbd, one, other);
        }
    }

    [Fact]
    public void Una_ficha_vale_para_todas_sus_variantes_porque_el_codigo_significa_lo_mismo()
    {
        // La huella del título en alemán es la misma en las tres variantes que comparten fichas.
        var different = Covered
            .Where(k => k.Code <= ushort.MaxValue)
            .Select(k => (k.Sgbd, Code: k.Code.ToString("X4")))
            .Where(k => File(k.Sgbd).Faults.TryGetValue(k.Code, out var entry)
                && entry[0] != Engine.Faults[k.Code][0])
            .Select(k => $"{k.Sgbd} {k.Code}");

        Assert.Empty(different);
        // Los códigos que BMW marca como «no se usa» no llevan ficha.
        Assert.Null(KnowledgeBase.Embedded.Find("d71n47c0", 0x4360));
    }

    /// <summary>
    /// En las DDE del F31 el mismo código puede estar escrito de dos maneras: la huella no vale. Lo que sí tiene que
    /// coincidir es de qué pieza hablan los títulos de los dos coches con la misma ficha.
    /// </summary>
    [Theory]
    [InlineData("La presión del turbo se queda por debajo de lo pedido", "presión del turbo demasiado baja")]
    [InlineData("La presión del turbo supera lo pedido", "presión del turbo demasiado alta")]
    [InlineData("Manguito del aire de carga suelto", "manguito del aire")]
    [InlineData("Filtro de partículas demasiado cargado", "muy cargado|resistencia al paso demasiado alta|masa de hollín|todavía se puede")]
    [InlineData("El filtro de partículas ya no se puede regenerar", "ya no se puede regenerar")]
    [InlineData("La válvula EGR no llega a la posición pedida", "^(Actuador|Posición del actuador) de la EGR")]
    [InlineData("Circuito de un calentador", "^Calentador del cilindro [1-4], activación")]
    [InlineData("Presión del raíl demasiado baja", "demasiado baja|presión mínima")]
    [InlineData("Presión del raíl demasiado alta", "demasiado alta|presión máxima")]
    [InlineData("Circuito eléctrico de un inyector", "^Inyector del cilindro [1-4], activación")]
    [InlineData("El motor no se calienta como debería", "termostato|sin aumento de temperatura")]
    [InlineData("El aceite del motor lleva demasiado gasóleo", "^Aceite del motor, (viscosidad|masa|estado)")]
    [InlineData("La refrigeración de la EGR rinde menos de lo previsto", "enfriador de la EGR")]
    [InlineData("Esterilla o sensor de la calefacción de un asiento", "^Calefacción del asiento.*(esterilla|sensor)")]
    [InlineData("Una luz exterior no funciona como debe", @"^(Segunda luz|Luz|Intermitente|Antiniebla) .*\([A-Z_0-9]+\): salida")]
    [InlineData("Centralita de la calefacción de un asiento", "^Calefacción del asiento.*(centralita|tensión|temperatura|positivo|falta)")]
    public void Los_codigos_del_F31_hablan_de_lo_mismo_que_su_ficha(string card, string expected)
    {
        var titles = Covered
            .Where(k => k.Code > ushort.MaxValue && KnowledgeBase.Embedded.Find(k.Sgbd, k.Code)!.Title == card)
            .Select(k => File(k.Sgbd).Faults.GetValueOrDefault(k.Code.ToString("X6"))?[1])
            .OfType<string>()
            .ToList();

        Assert.NotEmpty(titles);
        Assert.All(titles, t => Assert.Matches($"(?i){expected}", t));
    }

    /// <summary>El título de una ficha no dice de más: los códigos del F31 existen en alguna de sus DDE.</summary>
    [Fact]
    public void Todos_los_codigos_con_ficha_existen_en_su_centralita()
    {
        var unknown = Covered
            .GroupBy(k => k.Code)
            .Where(g => !g.Any(k => File(k.Sgbd).Faults.ContainsKey(g.Key.ToString(g.Key > ushort.MaxValue ? "X6" : "X4"))))
            .Select(g => g.Key.ToString("X"));

        Assert.Empty(unknown);
    }

    private static IEnumerable<(string Sgbd, int Code)> Covered =>
        KnowledgeBase.Embedded.Covered.Where(k => k.Sgbd != ObdTables.EngineVariant);

    private static readonly string[] TouringEngines = ["d72n47a0", "d70bx7a0", "d75bx7a0"];

    private static void AssertDifferentCards(string sgbd, int one, int other)
    {
        var first = KnowledgeBase.Embedded.Find(sgbd, one);
        var second = KnowledgeBase.Embedded.Find(sgbd, other);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first.Title, second.Title);
    }

    private static Translations.File File(string sgbd) => Translations.Embedded.Files.Single(f => f.Sgbd == sgbd);

    /// <summary>Las fichas de los BMW. Las del motor de gasolina se comprueban en <see cref="PetrolDataTests"/>.</summary>
    private static List<KnowledgeCard> Cards() =>
    [
        .. Covered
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

    /// <summary>
    /// Sin letras ni palabras alemanas, y escrita como un texto que se enseña tal cual. Empieza en mayúscula, salvo si
    /// lo primero es un nombre interno de BMW (<c>xDFC_…</c>).
    /// </summary>
    private static bool LooksSpanish(string text) =>
        text.Length > 0 && text == text.Trim() && !text.Contains("  ")
        && (!char.IsLower(text[0]) || text.Split(' ')[0].Contains('_'))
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
