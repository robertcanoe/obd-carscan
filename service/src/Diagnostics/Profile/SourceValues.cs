using System.Globalization;
using System.Net;

namespace ObdCarScan.Diagnostics.Profile;

/// <summary>Conversión de las celdas de las tablas de BMW, que vienen como texto.</summary>
internal static class SourceValues
{
    public static bool TryHex(string? text, out long value)
    {
        value = 0;
        if (text is null || !text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return long.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    public static string? Optional(string? text) =>
        string.IsNullOrWhiteSpace(text) || text is "-" or "--" ? null : text.Trim();

    /// <summary>Un texto para leer: la base de origen trae algunos con entidades HTML (<c>&amp;gt;</c>).</summary>
    public static string? Text(string? text) => Optional(WebUtility.HtmlDecode(text));

    public static double Number(string? text, double fallback)
    {
        var value = Optional(text);
        return value is not null && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            ? n
            : fallback;
    }

    /// <summary>Revisiones 0.x (o sin revisión): tablas sin madurar.</summary>
    public static bool IsImmatureRevision(string? revision)
    {
        var major = revision?.Split('.')[0].Trim();
        return !int.TryParse(major, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n == 0;
    }

    /// <summary>Quita el código que algunos textos repiten al principio (<c>2E3B EWS…</c>).</summary>
    public static string FaultText(string text, long code)
    {
        text = WebUtility.HtmlDecode(text);
        var prefix = code.ToString("X4", CultureInfo.InvariantCulture) + " ";
        return text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? text[prefix.Length..].Trim() : text.Trim();
    }

    /// <summary>Las dos letras de familia de una entrada como <c>12 .WB. 0040</c>.</summary>
    public static string? Family(string? addressRaw)
    {
        foreach (var token in (addressRaw ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length == 4 && token[0] == '.' && token[^1] == '.')
            {
                return token[1..^1];
            }
        }

        return null;
    }
}
