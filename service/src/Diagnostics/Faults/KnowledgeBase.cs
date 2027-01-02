using System.Globalization;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Faults;

/// <summary>Ficha propia de causas y comprobaciones (F-07), con su procedencia.</summary>
public sealed record KnowledgeCard(
    string Title,
    IReadOnlyList<string> Causes,
    IReadOnlyList<string> Checks,
    IReadOnlyList<string> Live,
    string? Warning,
    string Source,
    DateOnly Date,
    string Reviewer);

/// <remarks>
/// Los dos BMW llevan el mismo motor: una ficha vale para los dos, pero cada uno numera sus averías de una forma. Por eso las
/// variantes van en grupos, y cada ficha da los códigos de cada grupo. Los del Škoda son los estándar, como «P0301».
/// </remarks>
public sealed class KnowledgeBase
{
    /// <param name="Codes">Códigos de avería de cada grupo de variantes.</param>
    public sealed record Card(
        Dictionary<string, string[]> Codes, string Title, string[] Causes, string[] Checks, string[]? Live, string? Warning);

    /// <param name="Variants">Grupos de variantes en las que un código significa lo mismo.</param>
    public sealed record File(
        int Version, Dictionary<string, string[]> Variants, string Source, DateOnly Date, string Reviewer, Card[] Cards);

    private static readonly Lazy<KnowledgeBase> EmbeddedInstance =
        new(() => new KnowledgeBase(EmbeddedData.Load<File>("knowledge/")));

    private readonly Dictionary<(string Sgbd, int Code), KnowledgeCard> _cards = [];

    public KnowledgeBase(IEnumerable<File> files)
    {
        foreach (var file in files)
        {
            foreach (var card in file.Cards)
            {
                var entry = new KnowledgeCard(card.Title, card.Causes, card.Checks, card.Live ?? [], card.Warning,
                    file.Source, file.Date, file.Reviewer);
                foreach (var (group, code) in card.Codes.SelectMany(g => g.Value.Select(code => (g.Key, code))))
                {
                    var number = ObdCode.Parse(code) ?? int.Parse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    foreach (var sgbd in file.Variants[group])
                    {
                        if (!_cards.TryAdd((sgbd, number), entry))
                        {
                            throw new InvalidDataException($"Hay dos fichas para {sgbd} {code}.");
                        }
                    }
                }
            }
        }
    }

    public static KnowledgeBase Embedded => EmbeddedInstance.Value;

    public KnowledgeCard? Find(string sgbd, int code) => _cards.GetValueOrDefault((sgbd, code));

    public IReadOnlyCollection<(string Sgbd, int Code)> Covered => _cards.Keys;
}
