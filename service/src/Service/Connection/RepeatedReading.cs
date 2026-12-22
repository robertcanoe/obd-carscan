using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Connection;

/// <summary>Cuántos escaneos seguidos han leído lo mismo: la primera vez en un coche es la mejor prueba de que se lee bien.</summary>
/// <param name="Equal">Los últimos escaneos completos y seguidos que coinciden. Uno solo no se compara con nada.</param>
/// <param name="Scans">Cuáles son, el más reciente primero.</param>
/// <param name="Differences">En qué no coincide el más antiguo de ellos con el anterior; vacío si no hay otro que comparar.</param>
/// <param name="Compared">Con qué escaneo se han encontrado esas diferencias.</param>
public sealed record RepeatedReading(
    int Equal, int Needed, IReadOnlyList<long> Scans, IReadOnlyList<string> Differences, long? Compared)
{
    public const int Enough = 3;

    /// <summary>Con más tiempo entre dos escaneos, que algo cambie ya es normal.</summary>
    private static readonly TimeSpan Close = TimeSpan.FromHours(1);

    public static RepeatedReading Of(ScanStore store, long? vehicleId)
    {
        var scans = vehicleId is null ? [] : store.List(20, vehicleId).Where(s => s.Complete && s.Scope is null).ToList();
        var equal = new List<long>();
        StoredScan? last = null;
        foreach (var summary in scans)
        {
            var scan = store.Get(summary.Id)!;
            if (last is not null)
            {
                if (last.Result.StartedAt - scan.Result.StartedAt > Close)
                {
                    break;
                }

                if (ScanRepeatability.Differences(scan.Result, last.Result) is { Count: > 0 } differences)
                {
                    return new RepeatedReading(equal.Count, Enough, equal, differences, scan.Id);
                }
            }

            equal.Add(scan.Id);
            last = scan;
        }

        return new RepeatedReading(equal.Count, Enough, equal, [], null);
    }
}
