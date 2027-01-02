using System.Globalization;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Live;

/// <summary>CSV de una grabación con unidades y variante (T-306).</summary>
public static class RecordingCsv
{
    public static string Write(RecordingDetail recording, IReadOnlyList<StoredSample> samples, DataOrigin origin)
    {
        var summary = recording.Summary;
        var source = Csv.Source(origin);
        var csv = Csv.Begin(origin);
        csv.Append("# Grabación: ").Append(Csv.Line(summary.Name)).Append('\n')
            .Append("# Coche: ").Append(recording.Car.Name).Append('\n')
            .Append("# Variante de ").Append(recording.Car.EngineName).Append(": ").Append(summary.Sgbd).Append('\n')
            .Append("# Inicio: ").Append(summary.StartedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)).Append('\n')
            .Append("# Valores sin validar en el coche salvo que se haya contrastado cada parámetro.\n");
        csv.Append("t_s;hora;origen;marca");
        foreach (var channel in recording.Channels)
        {
            var unit = channel.Unit is null ? "" : $" [{channel.Unit}]";
            csv.Append(';').Append(Csv.Field($"{channel.Label} ({channel.Parameter}){unit}"));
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
            csv.Append((sample.TimeMs / 1000.0).ToString("0.000", Csv.Comma)).Append(';')
                .Append(at.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(';')
                .Append(source).Append(';')
                .Append(Csv.Field(string.Join(" / ", labels)));
            foreach (var value in sample.Values)
            {
                csv.Append(';');
                if (float.IsFinite(value))
                {
                    csv.Append(((double)value).ToString("0.###", Csv.Comma));
                }
            }

            csv.Append('\n');
        }

        return csv.ToString();
    }
}
