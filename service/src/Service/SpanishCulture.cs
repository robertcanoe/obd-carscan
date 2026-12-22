using System.Globalization;

namespace ObdCarScan.Service;

/// <summary>El servicio funciona sin ICU (globalización invariante): el formato español se define aquí.</summary>
public static class SpanishCulture
{
    public static CultureInfo Value { get; } = Create();

    private static CultureInfo Create()
    {
        string[] months = ["enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto",
            "septiembre", "octubre", "noviembre", "diciembre", ""];
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.NumberFormat.NumberGroupSeparator = ".";
        culture.DateTimeFormat.MonthNames = months;
        culture.DateTimeFormat.MonthGenitiveNames = months;
        return CultureInfo.ReadOnly(culture);
    }
}
