using System.Text.RegularExpressions;
using ObdCarScan.Diagnostics.Faults;

namespace ObdCarScan.Tests.Faults;

/// <summary>Los datos propios incluidos en el binario: traducciones (T-204) y fichas (T-208).</summary>
public sealed partial class OwnDataTests
{
    [Fact]
    public void La_DDE_del_coche_tiene_todos_sus_textos_traducidos_y_marcados_como_automaticos()
    {
        var file = Translations.Embedded.Files.Single(f => f.Sgbd == "d71n47c0");

        Assert.Equal(772, file.Faults.Count);
        Assert.Equal("automatic", file.Review);
        Assert.All(Translations.Embedded.Files, f =>
        {
            Assert.Equal("automatic", f.Review);
            Assert.All(f.Faults.Values.Concat(f.Environment.Values).Concat(f.Symptoms.Values), entry =>
            {
                Assert.Equal(2, entry.Length);
                Assert.Matches(HexDigest(), entry[0]);
                Assert.NotEmpty(entry[1]);
            });
        });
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
        var cards = KnowledgeBase.Embedded.Covered
            .Select(key => KnowledgeBase.Embedded.Find(key.Sgbd, key.Code)!)
            .Distinct()
            .ToList();

        Assert.True(cards.Count >= 25, $"Solo hay {cards.Count} fichas.");
        Assert.Contains(cards, c => c.Title.Contains(topic, StringComparison.OrdinalIgnoreCase));
        Assert.All(cards, c =>
        {
            Assert.NotEmpty(c.Source);
            Assert.NotEmpty(c.Reviewer);
            Assert.NotEmpty(c.Causes);
            Assert.NotEmpty(c.Checks);
        });
    }

    [GeneratedRegex("^[0-9a-f]{8}$")]
    private static partial Regex HexDigest();
}
