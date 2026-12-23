using System.Text.Json;
using ObdCarScan.Diagnostics.Faults;

namespace ObdCarScan.Diagnostics.Vehicle;

/// <summary>Nombres en español de los tipos de intervalo de servicio, por su código corto.</summary>
public static class ServiceKinds
{
    private sealed record File(Dictionary<string, string> Names);

    private static readonly Lazy<Dictionary<string, string>> Names = new(() =>
        EmbeddedData.Load<File>("service/").SelectMany(f => f.Names)
            .ToDictionary(n => n.Key, n => n.Value, StringComparer.OrdinalIgnoreCase));

    public static string? Spanish(string shortName) => Names.Value.GetValueOrDefault(shortName);
}
