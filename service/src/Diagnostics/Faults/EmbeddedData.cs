using System.Reflection;
using System.Text.Json;

namespace ObdCarScan.Diagnostics.Faults;

/// <summary>Lee los JSON propios incluidos en el ensamblado.</summary>
internal static class EmbeddedData
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static IEnumerable<T> Load<T>(string folder)
        where T : class
    {
        var assembly = typeof(EmbeddedData).Assembly;
        foreach (var name in assembly.GetManifestResourceNames())
        {
            // En Windows, el directorio del recurso puede llevar la barra invertida.
            if (!name.Replace('\\', '/').StartsWith(folder, StringComparison.Ordinal))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(name)!;
            yield return JsonSerializer.Deserialize<T>(stream, Options)
                ?? throw new InvalidDataException($"Recurso vacío: {name}");
        }
    }
}
