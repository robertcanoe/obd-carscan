using System.Globalization;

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

public sealed class KnowledgeBase
{
    public sealed record Card(
        string[] Codes, string Title, string[] Causes, string[] Checks, string[]? Live, string? Warning);

    public sealed record File(int Version, string[] Variants, string Source, DateOnly Date, string Reviewer, Card[] Cards);

    private static readonly Lazy<KnowledgeBase> EmbeddedInstance =
        new(() => new KnowledgeBase(EmbeddedData.Load<File>("knowledge/")));

    private readonly Dictionary<(string Sgbd, ushort Code), KnowledgeCard> _cards = [];

    public KnowledgeBase(IEnumerable<File> files)
    {
        foreach (var file in files)
        {
            foreach (var card in file.Cards)
            {
                var entry = new KnowledgeCard(card.Title, card.Causes, card.Checks, card.Live ?? [], card.Warning,
                    file.Source, file.Date, file.Reviewer);
                foreach (var code in card.Codes)
                {
                    var number = ushort.Parse(code, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                    foreach (var sgbd in file.Variants)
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

    public KnowledgeCard? Find(string sgbd, ushort code) => _cards.GetValueOrDefault((sgbd, code));

    public IReadOnlyCollection<(string Sgbd, ushort Code)> Covered => _cards.Keys;
}
