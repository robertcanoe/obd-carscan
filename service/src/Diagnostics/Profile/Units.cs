namespace ObdCarScan.Diagnostics.Profile;

/// <summary>
/// Unidades tal como se enseñan. La base de datos las escribe de muchas maneras (en alemán, en inglés o
/// como marcadores de tipo); el valor no cambia, solo su nombre.
/// </summary>
public static class Units
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["degC"] = "°C", ["deg C"] = "°C", ["Grad C"] = "°C", ["Grd C"] = "°C",
        ["Grad KW"] = "° cigüeñal", ["°KW"] = "° cigüeñal", ["°CRK"] = "° cigüeñal", ["°CrS"] = "° cigüeñal",
        ["deg CrS"] = "° cigüeñal", ["degCrS"] = "° cigüeñal", ["degCrs"] = "° cigüeñal",
        ["Grad"] = "°", ["deg"] = "°",
        ["mg/hub"] = "mg/embolada", ["mg/Hub"] = "mg/embolada", ["mg/stk"] = "mg/embolada",
        ["mg/inj"] = "mg/inyección", ["mg/cyc"] = "mg/ciclo",
        ["mm3/s"] = "mm³/s", ["mm^3/inj"] = "mm³/inyección", ["m^3/h"] = "m³/h", ["hPa/(m^3/h)"] = "hPa/(m³/h)",
        ["m/s^2"] = "m/s²", ["cm^2"] = "cm²", ["us"] = "µs", ["Volt"] = "V", ["mv"] = "mV", ["Ampere"] = "A",
        ["Ohm"] = "Ω", ["ohm"] = "Ω", ["Km"] = "km", ["Kg/h"] = "kg/h", ["Stunden"] = "h", ["Sek."] = "s",
        ["Jahr"] = "años", ["U/min"] = "rpm", ["1/min"] = "rpm", ["L"] = "l", ["ul"] = "µl", ["0/oo"] = "‰",
        ["%."] = "%",
        // Marcadores de tipo, no unidades.
        ["hex"] = "", ["Hex"] = "", ["HEX"] = "", ["1"] = "", ["1/1"] = "", ["0"] = "", ["0/1"] = "",
        ["0-n"] = "", ["0_1"] = "", ["bin"] = "", ["text"] = "", ["-"] = "",
    };

    public static string? Display(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
        {
            return null;
        }

        var trimmed = unit.Trim();
        var name = Names.GetValueOrDefault(trimmed, trimmed);
        return name.Length == 0 ? null : name;
    }
}
