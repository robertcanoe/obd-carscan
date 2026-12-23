using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Faults;

/// <summary>Un texto de síntoma o causa de las tablas de BMW.</summary>
/// <param name="Key">Número en su tabla: el bit de síntoma o el tipo propio de la variante.</param>
/// <param name="Specific">Es la causa concreta de esa avería, no el síntoma genérico.</param>
public sealed record SymptomEntry(ushort Key, string Text, bool Specific);

/// <summary>
/// Qué detecta la centralita en una avería. El síntoma son los cuatro bits bajos del estado, y su texto está en
/// una de dos tablas: la genérica (<c>FARTTEXTE</c>) o, en las variantes que la tienen, la de causas concretas
/// de cada avería (<c>FARTTYP</c> y <c>FARTTEXTEINDIVIDUELL</c>).
/// </summary>
public static class FaultSymptoms
{
    private static readonly byte[] Bits = [1, 2, 4, 8];

    /// <summary>Lo que señala el estado, o null si el estado no señala nada que BMW describa.</summary>
    public static SymptomEntry? Read(VariantData variant, ushort code, FaultStatus status)
    {
        var specific = Possible(variant, code);
        if (specific.Count == 0)
        {
            return variant.SymptomTexts.TryGetValue(status.Symptom, out var text)
                ? new SymptomEntry(status.Symptom, text, Specific: false)
                : null;
        }

        // Con causas propias, el texto genérico confundiría: la DDE usa el bit de «por encima» para todo.
        return variant.FaultTypes.TryGetValue((code, status.Symptom), out var type)
            ? specific.First(e => e.Key == type)
            : null;
    }

    /// <summary>Las causas concretas que BMW asocia a una avería, sin repetir.</summary>
    public static IReadOnlyList<SymptomEntry> Possible(VariantData variant, ushort code) =>
    [
        .. Bits.Select(bit => variant.FaultTypes.TryGetValue((code, bit), out var type) ? type : (ushort)0)
            .Where(type => type != 0 && variant.TypeTexts.ContainsKey(type))
            .Distinct()
            .Select(type => new SymptomEntry(type, variant.TypeTexts[type], Specific: true)),
    ];

    /// <summary>
    /// Lo que dice el byte de tipo ampliado: en cada grupo de bits, la primera máscara que coincide. Sin tabla o sin
    /// reparto en grupos no se interpreta.
    /// </summary>
    public static IReadOnlyList<ExtendedType> Extended(VariantData variant, byte value)
    {
        if (variant.ExtendedGroups is not { } groups || variant.ExtendedTypes.Count == 0)
        {
            return [];
        }

        var found = new List<ExtendedType>();
        foreach (var group in groups.Where(g => g != '0').Distinct().Order())
        {
            var match = variant.ExtendedTypes.FirstOrDefault(t => Matches(t.Mask, groups, group, value));
            if (match is not null)
            {
                found.Add(match);
            }
        }

        return found;
    }

    private static bool Matches(string mask, string groups, char group, byte value)
    {
        for (var i = 0; i < mask.Length; i++)
        {
            if (mask[i] == 'x')
            {
                continue;
            }

            // La posición 0 es el bit 7.
            var bit = ((value >> (7 - i)) & 1) == 1 ? '1' : '0';
            if (groups[i] != group || mask[i] != bit)
            {
                return false;
            }
        }

        return true;
    }
}
