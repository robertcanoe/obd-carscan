using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;

namespace ObdCarScan.Diagnostics.Faults;

/// <param name="Before">Estado en el primer escaneo, o null si no estaba.</param>
/// <param name="After">Estado en el segundo escaneo, o null si ya no está.</param>
public sealed record ComparedFault(ushort Code, byte? Before, byte? After);

/// <param name="Comparable">False si el módulo no se leyó en alguno de los dos: no se concluye nada.</param>
public sealed record ModuleComparison(
    byte Address,
    bool Comparable,
    string? Reason,
    IReadOnlyList<ComparedFault> New,
    IReadOnlyList<ComparedFault> Gone,
    IReadOnlyList<ComparedFault> Persistent);

/// <summary>Compara dos escaneos (T-206). Los módulos fuera de un reintento parcial no se comparan.</summary>
public static class ScanComparison
{
    public static IReadOnlyList<ModuleComparison> Compare(ScanResult before, ScanResult after)
    {
        var first = before.Modules.ToDictionary(m => m.Address);
        var second = after.Modules.ToDictionary(m => m.Address);
        var result = new List<ModuleComparison>();
        foreach (var address in first.Keys.Union(second.Keys).Order())
        {
            first.TryGetValue(address, out var a);
            second.TryGetValue(address, out var b);
            if ((a is null && before.Scope is not null) || (b is null && after.Scope is not null))
            {
                continue;
            }

            if (Absent(a) && Absent(b))
            {
                continue;
            }

            var reason = Unreadable(a, "anterior") ?? Unreadable(b, "posterior");
            if (reason is not null)
            {
                result.Add(new ModuleComparison(address, false, reason, [], [], []));
                continue;
            }

            var old = Statuses(a!);
            var now = Statuses(b!);
            result.Add(new ModuleComparison(address, true, null,
                now.Where(f => !old.ContainsKey(f.Key)).Select(f => new ComparedFault(f.Key, null, f.Value)).ToList(),
                old.Where(f => !now.ContainsKey(f.Key)).Select(f => new ComparedFault(f.Key, f.Value, null)).ToList(),
                old.Where(f => now.ContainsKey(f.Key))
                    .Select(f => new ComparedFault(f.Key, f.Value, now[f.Key])).ToList()));
        }

        return result;
    }

    /// <summary>No contestó, y no se sabe que el coche lo lleve: no hay nada que comparar.</summary>
    private static bool Absent(ModuleScan? module) => module is null or { Status: ResultStatus.NotInstalled };

    /// <summary>
    /// Estado de cada avería. Si una centralita repite un código en su lista, cuentan juntos los dos estados.
    /// </summary>
    private static Dictionary<ushort, byte> Statuses(ModuleScan module) => module.Faults!
        .GroupBy(f => f.Code).ToDictionary(g => g.Key, g => (byte)g.Aggregate(0, (all, f) => all | f.Status));

    private static string? Unreadable(ModuleScan? module, string which) => module switch
    {
        null => $"No se leyó en el escaneo {which}.",
        { Status: not ResultStatus.Ok } => $"No contestó en el escaneo {which}.",
        { Faults: null } => $"No se pudieron leer sus averías en el escaneo {which}.",
        _ => null,
    };
}
