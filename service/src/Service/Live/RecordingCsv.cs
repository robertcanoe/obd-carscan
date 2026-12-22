using System.Globalization;
using System.Text;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Live;

/// <summary>
/// CSV de una grabación con unidades y variante (T-306). Separado por punto y coma y con coma decimal,
/// como lo abren las hojas de cálculo en español.
/// </summary>
public static class RecordingCsv
{
    private static readonly NumberFormatInfo Comma = new() { NumberDecimalSeparator = "," };

    /// <param name="origin">Va también en cada fila: al abrir el fichero, los comentarios se pueden perder.</param>
    public static string Write(RecordingDetail recording, IReadOnlyList<StoredSample> samples, DataOrigin origin)
    {
        var summary = recording.Summary;
        var source = origin == DataOrigin.Simulated ? "SIMULADO" : "coche";
        var csv = new StringBuilder();
        if (origin == DataOrigin.Simulated)
        {
            csv.Append("# ").Append(DataOrigins.Notice).Append('\n');
        }

        csv.Append("# OBD CarScan ").Append(AppInfo.Version).Append('\n')
            .Append("# Grabación: ").Append(Line(summary.Name)).Append('\n')
            .Append("# Variante de la DDE: ").Append(summary.Sgbd).Append('\n')
            .Append("# Inicio: ").Append(summary.StartedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)).Append('\n')
            .Append("# Valores sin validar en el coche salvo que se haya contrastado cada parámetro.\n");
        csv.Append("t_s;hora;origen;marca");
        foreach (var channel in recording.Channels)
        {
            var unit = channel.Unit is null ? "" : $" [{channel.Unit}]";
            csv.Append(';').Append(Field($"{channel.Label} ({channel.Parameter}){unit}"));
        }

        csv.Append('\n');
        var markers = new Queue<RecordingMarker>(recording.Markers);
        for (var i = 0; i < samples.Count; i++)
        {
            var sample = samples[i];
            var labels = new List<string>();
            while (markers.Count > 0 && (markers.Peek().TimeMs <= sample.TimeMs || i == samples.Count - 1))
            {
                labels.Add(markers.Dequeue().Label);
            }

            var at = summary.StartedAt.AddMilliseconds(sample.TimeMs).ToLocalTime();
            csv.Append((sample.TimeMs / 1000.0).ToString("0.000", Comma)).Append(';')
                .Append(at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(';')
                .Append(source).Append(';')
                .Append(Field(string.Join(" / ", labels)));
            foreach (var value in sample.Values)
            {
                csv.Append(';');
                if (float.IsFinite(value))
                {
                    csv.Append(((double)value).ToString("0.###", Comma));
                }
            }

            csv.Append('\n');
        }

        return csv.ToString();
    }

    private static string Line(string text) => text.ReplaceLineEndings(" ");

    /// <summary>Entre comillas si hace falta; sin fórmulas que una hoja de cálculo pueda ejecutar.</summary>
    private static string Field(string text)
    {
        var value = Line(text);
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@')
        {
            value = "'" + value;
        }

        return value.AsSpan().IndexOfAny(';', '"') >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
    }
}
