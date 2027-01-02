using System.Globalization;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Códigos de avería estándar (ISO 15031-6): dos bytes que se escriben con una letra y cuatro cifras. <c>0301</c> es «P0301».
/// </summary>
public static class ObdCode
{
    /// <summary>Motor y cambio, chasis, carrocería y red.</summary>
    private const string Letters = "PCBU";

    public static string Format(int code) => string.Create(CultureInfo.InvariantCulture,
        $"{Letters[(code >> 14) & 3]}{(code >> 12) & 3}{code & 0xFFF:X3}");

    /// <summary>Null si no es un código.</summary>
    public static int? Parse(string text) =>
        text.Length == 5 && Letters.IndexOf(text[0], StringComparison.Ordinal) is >= 0 and var letter
        && text[1] is >= '0' and <= '3'
        && int.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var rest)
            ? (letter << 14) | ((text[1] - '0') << 12) | rest
            : null;

    /// <summary>
    /// El significado lo fija la norma y es igual en todas las marcas. Los demás los define cada fabricante: el mismo código puede ser
    /// otra cosa en otro coche.
    /// </summary>
    public static bool IsStandard(int code) => ((code >> 14) & 3, (code >> 12) & 3) switch
    {
        (_, 0) => true,
        (0, 2) => true,
        // P34xx a P39xx son de la norma; P30xx a P33xx, del fabricante.
        (0, 3) => ((code >> 8) & 0xF) is >= 4 and <= 9,
        (3, 3) => true,
        _ => false,
    };
}
