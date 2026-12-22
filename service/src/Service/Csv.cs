using System.Globalization;
using System.Text;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service;

/// <summary>Lo común a los CSV que se exportan: separados por punto y coma y con coma decimal, como los abren las hojas en español.</summary>
internal static class Csv
{
    public static readonly NumberFormatInfo Comma = new() { NumberDecimalSeparator = "," };

    /// <summary>De dónde salen los datos. Va en cada fila: al abrir el fichero, los comentarios se pueden perder.</summary>
    public static string Source(DataOrigin origin) => origin == DataOrigin.Simulated ? "SIMULADO" : "coche";

    public static StringBuilder Begin(DataOrigin origin)
    {
        var csv = new StringBuilder();
        if (origin == DataOrigin.Simulated)
        {
            csv.Append("# ").Append(DataOrigins.Notice).Append('\n');
        }

        return csv.Append("# OBD CarScan ").Append(AppInfo.Version).Append('\n');
    }

    public static void Row(StringBuilder csv, params IEnumerable<string?> fields) =>
        csv.AppendJoin(';', fields.Select(f => Field(f ?? ""))).Append('\n');

    public static string Line(string text) => text.ReplaceLineEndings(" ");

    /// <summary>Entre comillas si hace falta; sin fórmulas que una hoja de cálculo pueda ejecutar.</summary>
    public static string Field(string text)
    {
        var value = Line(text);
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(';', '"') >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
    }
}
