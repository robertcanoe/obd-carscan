using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ObdCarScan.Diagnostics.Faults;

/// <summary>
/// Traducciones propias al español, indexadas por variante y código. Cada una guarda la huella del
/// texto alemán del que salió: si la base de datos cambia ese texto, la traducción deja de usarse.
/// </summary>
public sealed class Translations
{
    /// <param name="Review"><c>automatic</c> mientras no la revise una persona.</param>
    public sealed record File(
        string Sgbd,
        string Language,
        string Review,
        Dictionary<string, string[]> Faults,
        Dictionary<string, string[]> Symptoms,
        Dictionary<string, string[]> Environment,
        Dictionary<string, string[]>? Parameters = null);

    private static readonly Lazy<Translations> EmbeddedInstance =
        new(() => new Translations(EmbeddedData.Load<File>("i18n/")));

    private readonly Dictionary<string, File> _files;

    public Translations(IEnumerable<File> files) =>
        _files = files.Where(f => f.Language == "es").ToDictionary(f => f.Sgbd, StringComparer.OrdinalIgnoreCase);

    public static Translations Embedded => EmbeddedInstance.Value;

    public IReadOnlyCollection<File> Files => _files.Values;

    public Translation? Fault(string sgbd, ushort code, string? german) =>
        Find(sgbd, f => f.Faults, code.ToString("X4", CultureInfo.InvariantCulture), german);

    public Translation? Symptom(string sgbd, ushort code, string? german) =>
        Find(sgbd, f => f.Symptoms, code.ToString("X2", CultureInfo.InvariantCulture), german);

    public Translation? Environment(string sgbd, ushort id, string? german) =>
        Find(sgbd, f => f.Environment, id.ToString("X4", CultureInfo.InvariantCulture), german);

    /// <summary>Nombre en español de un parámetro en vivo.</summary>
    public Translation? Parameter(string sgbd, string name, string? german) => Find(sgbd, f => f.Parameters, name, german);

    public static string Digest(string german) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(german)))[..8];

    private Translation? Find(string sgbd, Func<File, Dictionary<string, string[]>?> table, string key, string? german)
    {
        if (german is null || !_files.TryGetValue(sgbd, out var file)
            || table(file)?.TryGetValue(key, out var entry) != true || entry!.Length != 2 || entry[0] != Digest(german))
        {
            return null;
        }

        return new Translation(entry[1], file.Review);
    }
}

/// <param name="Review">Quién la ha revisado: <c>automatic</c> si nadie.</param>
public sealed record Translation(string Text, string Review);
