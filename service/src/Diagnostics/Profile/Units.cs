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
        // Las de la serie F, escritas aún de más maneras.
        ["mBar"] = "mbar", ["mVolt"] = "mV", ["sec"] = "s", ["Sec"] = "s", ["Rad/s"] = "rad/s", ["uA"] = "µA",
        ["m^2/s^2"] = "m²/s²", ["m/s^3"] = "m/s³", ["1/Ohm"] = "1/Ω", ["degStWhl"] = "° volante", ["degLW"] = "° volante",
        ["bar/degCrS"] = "bar/° cigüeñal", ["m^3"] = "m³", ["Grad/s"] = "°/s", ["deg/s"] = "°/s", ["Prozent"] = "%",
        ["Sekunden"] = "s", ["Minuten"] = "min", ["Watt"] = "W", ["Bar"] = "bar", ["Tage"] = "días", ["Tag"] = "días",
        ["second"] = "s", ["seconds"] = "s", ["sek"] = "s", ["msec"] = "ms", ["Millisekunden"] = "ms", ["Min."] = "min",
        ["Std."] = "h", ["Std"] = "h", ["month"] = "meses", ["zyklus"] = "ciclos", ["cyc"] = "ciclos",
        ["volt"] = "V", ["Volts"] = "V", ["VOLT"] = "V", ["Millivolt"] = "mV", ["kOhm"] = "kΩ", ["mOhm"] = "mΩ",
        ["Km/h"] = "km/h", ["kmh"] = "km/h", ["kph"] = "km/h", ["Upm"] = "rpm", ["/min"] = "rpm", ["1/min/s"] = "rpm/s",
        ["m/s*s"] = "m/s²", ["m/(s*s)"] = "m/s²", ["rad/sec"] = "rad/s", ["° (Grad)/sec"] = "°/s", ["° (Grad)"] = "°",
        ["° KW"] = "° cigüeñal", ["°c"] = "°C", ["° C"] = "°C", ["ºC"] = "°C", ["degrees C"] = "°C", ["Celsius"] = "°C",
        ["Grad_C"] = "°C", ["° (Grad) Cel."] = "°C", ["lx"] = "lux", ["Liter"] = "l", ["A^2"] = "A²",
        ["Ink"] = "pasos", ["Inkremente"] = "pasos", ["Schritte"] = "pasos",
        // Porcentajes de algo que ya dice el nombre: mariposa, pedal o tiempo de activación.
        ["%DK"] = "%", ["% DK"] = "%", ["%PED"] = "%", ["% TV"] = "%",
        // Marcadores de tipo, no unidades.
        ["hex"] = "", ["Hex"] = "", ["HEX"] = "", ["1"] = "", ["1/1"] = "", ["0"] = "", ["0/1"] = "",
        ["0-n"] = "", ["0_1"] = "", ["bin"] = "", ["text"] = "", ["-"] = "",
        ["Text"] = "", ["TEXT"] = "", ["Zustand"] = "", ["n/a"] = "", ["DEC (unspecified)"] = "", ["dec"] = "", ["dez"] = "",
        ["Counts"] = "", ["counts"] = "", ["count"] = "", ["Bit"] = "", ["bit"] = "", ["BIT"] = "", ["Byte"] = "",
        ["BIN"] = "", ["Enum"] = "", ["enum"] = "", ["Zahl"] = "", ["Anzahl"] = "", ["DATA"] = "", ["ASCII"] = "",
        ["Status"] = "", ["Stufe"] = "", ["Wert"] = "", ["verbal"] = "", ["dezimal"] = "", ["Digit"] = "", ["digital"] = "",
        ["Analog"] = "", ["Int"] = "", ["ja/nein"] = "", ["ratio"] = "", ["Tasten"] = "", ["?"] = "",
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
