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
        Dictionary<string, string[]>? Parameters = null,
        Dictionary<string, string[]>? Types = null,
        Dictionary<string, string[]>? Extended = null,
        Dictionary<string, string[]>? Values = null,
        Dictionary<string, string[]>? Info = null,
        Dictionary<string, string[]>? Pcodes = null);

    /// <summary>La tabla de códigos P, común a todas las variantes.</summary>
    private const string PcodeTable = "t_pcod";

    private static readonly Lazy<Translations> EmbeddedInstance =
        new(() => new Translations(EmbeddedData.Load<File>("i18n/")));

    private readonly Dictionary<string, File> _files;

    public Translations(IEnumerable<File> files) =>
        _files = files.Where(f => f.Language == "es").ToDictionary(f => f.Sgbd, StringComparer.OrdinalIgnoreCase);

    public static Translations Embedded => EmbeddedInstance.Value;

    public IReadOnlyCollection<File> Files => _files.Values;

    /// <param name="code">En la serie F, seis cifras: ahí todos los códigos pasan de FFFF.</param>
    public Translation? Fault(string sgbd, int code, string? german) => Find(sgbd, f => f.Faults, Key(code), german);

    public Translation? Symptom(string sgbd, ushort code, string? german) =>
        Find(sgbd, f => f.Symptoms, code.ToString("X2", CultureInfo.InvariantCulture), german);

    public Translation? Environment(string sgbd, ushort id, string? german) =>
        Find(sgbd, f => f.Environment, id.ToString("X4", CultureInfo.InvariantCulture), german);

    /// <summary>Causa concreta de una avería (número de <c>FARTTEXTEINDIVIDUELL</c>).</summary>
    public Translation? Type(string sgbd, ushort type, string? german) =>
        Find(sgbd, f => f.Types, type.ToString("X4", CultureInfo.InvariantCulture), german);

    /// <summary>Significado del byte de tipo ampliado, por su máscara de bits.</summary>
    public Translation? Extended(string sgbd, string mask, string? german) => Find(sgbd, f => f.Extended, mask, german);

    /// <summary>Valor de una lista de un dato ambiental.</summary>
    public Translation? Value(string sgbd, string list, long value, string? german) =>
        Find(sgbd, f => f.Values, $"{list.ToUpperInvariant()}:{value.ToString("X2", CultureInfo.InvariantCulture)}", german);

    /// <remarks>En las DDE de la serie F las dos memorias comparten textos: los iguales se guardan una vez, con las averías.</remarks>
    public Translation? Info(string sgbd, int code, string? german) =>
        Find(sgbd, f => f.Info, Key(code), german) ?? Find(sgbd, f => f.Faults, Key(code), german);

    /// <summary>Nombre en español de un parámetro en vivo.</summary>
    public Translation? Parameter(string sgbd, string name, string? german) => Find(sgbd, f => f.Parameters, name, german);

    /// <summary>Significado de un código P, como «P0299». Están los de un motor diésel de cuatro cilindros.</summary>
    public Translation? Pcode(string code, string? german) => Find(PcodeTable, f => f.Pcodes, code, german);

    /// <summary>
    /// Los códigos estándar que hay en español, sin mirar de qué texto salieron: su significado lo fija la norma y vale para cualquier
    /// marca.
    /// </summary>
    public IEnumerable<KeyValuePair<string, string>> StandardCodes =>
        _files.GetValueOrDefault(PcodeTable)?.Pcodes?.Select(p => KeyValuePair.Create(p.Key, p.Value[1])) ?? [];

    private static string Key(int code) => code.ToString(code > 0xFFFF ? "X6" : "X4", CultureInfo.InvariantCulture);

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

/// <summary>Un texto de BMW con su traducción propia, si la hay.</summary>
public sealed record BmwText(string Original, Translation? Translation)
{
    /// <summary>Lo que se enseña: en español si hay traducción.</summary>
    public string Text => Translation?.Text ?? Original;
}
