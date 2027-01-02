using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Scanning;

/// <summary>
/// Si dos escaneos seguidos han leído lo mismo. El coche no cambia en unos minutos: lo que aparece en uno y no en el otro señala a
/// la comunicación. No se mira el estado de cada avería, que sí puede cambiar por sí solo.
/// </summary>
public static class ScanRepeatability
{
    /// <returns>Cada diferencia en una frase; ninguna si han leído lo mismo.</returns>
    public static IReadOnlyList<string> Differences(ScanResult before, ScanResult after)
    {
        var first = before.Modules.ToDictionary(m => m.Address);
        var second = after.Modules.ToDictionary(m => m.Address);
        var differences = new List<string>();
        foreach (var address in first.Keys.Union(second.Keys).Order())
        {
            var name = after.Model.Module(address).ShortName;
            var (a, b) = (first.GetValueOrDefault(address), second.GetValueOrDefault(address));
            if (Answered(a) != Answered(b))
            {
                differences.Add($"{name} solo contestó {(Answered(a) ? "la primera" : "la segunda")} vez.");
            }
            else if (Read(a) != Read(b))
            {
                differences.Add($"Las averías de {name} solo se pudieron leer {(Read(a) ? "la primera" : "la segunda")} vez.");
            }
            else if (Read(a) && Read(b))
            {
                AddFaults(differences, after.Model, address, name, a!, b!);
            }
        }

        return differences;
    }

    private static void AddFaults(
        List<string> differences, CarModel model, byte address, string name, ModuleScan before, ModuleScan after)
    {
        var (old, now) = (Codes(before), Codes(after));
        foreach (var code in old.Except(now).Order())
        {
            differences.Add($"{name}: la avería {model.FaultCode(address, code)} solo salió la primera vez.");
        }

        foreach (var code in now.Except(old).Order())
        {
            differences.Add($"{name}: la avería {model.FaultCode(address, code)} solo salió la segunda vez.");
        }
    }

    private static bool Answered(ModuleScan? module) => module?.Status is ResultStatus.Ok;

    private static bool Read(ModuleScan? module) => module is { Status: ResultStatus.Ok, Faults: not null };

    private static HashSet<int> Codes(ModuleScan module) => [.. module.Faults!.Select(f => f.Code)];
}
