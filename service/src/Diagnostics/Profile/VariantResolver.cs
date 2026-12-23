using System.Text.RegularExpressions;

namespace ObdCarScan.Diagnostics.Profile;

/// <summary>Resultado de buscar la variante de un módulo identificado.</summary>
/// <param name="Sgbd">Null si no se reconoce o hay varias posibles.</param>
public sealed record VariantMatch(string? Sgbd, IReadOnlyList<string> Candidates);

/// <summary>
/// Busca la variante por dirección e índice; las letras de familia y el chasis desempatan. Nunca se
/// elige entre dos posibles: en ese caso el módulo queda sin identificar.
/// </summary>
public static partial class VariantResolver
{
    [GeneratedRegex("\"E[89][0-9]\"")]
    private static partial Regex E8xE9xChassis();

    public static VariantMatch Resolve(
        IReadOnlyList<RoutingEntry> routing, byte address, ushort variantIndex, string? family)
    {
        // Una familia distinta descarta el candidato: es otra centralita aunque coincida el índice.
        var candidates = routing
            .Where(r => r.Address == address && r.VariantIndex == variantIndex
                        && (r.Family is null || family is null || r.Family == family))
            .ToList();
        candidates = Narrow(candidates, r => r.Family is not null && r.Family == family);
        candidates = Narrow(candidates, r => E8xE9xChassis().IsMatch(r.Chassis));

        var sgbds = candidates.Select(c => c.Sgbd).Distinct(StringComparer.Ordinal).ToList();
        return new VariantMatch(sgbds.Count == 1 ? sgbds[0] : null, sgbds);
    }

    /// <summary>Aplica un criterio de desempate solo si deja algún candidato.</summary>
    private static List<RoutingEntry> Narrow(List<RoutingEntry> candidates, Func<RoutingEntry, bool> keep)
    {
        if (candidates.Select(c => c.Sgbd).Distinct(StringComparer.Ordinal).Count() <= 1)
        {
            return candidates;
        }

        var narrowed = candidates.Where(keep).ToList();
        return narrowed.Count > 0 ? narrowed : candidates;
    }
}
