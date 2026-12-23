namespace ObdCarScan.Service.Live;

/// <summary>Lo más bajo, lo medio y lo más alto de un canal en el tramo que se mira, con todas sus lecturas.</summary>
public sealed record ChannelStats(double Minimum, double Average, double Maximum, int Samples);

/// <param name="T">Milisegundos desde el inicio.</param>
/// <param name="Series">Una por canal, alineada con <c>T</c>; null es un hueco.</param>
/// <param name="Stats">Una por canal; null si no tiene ninguna lectura en ese tramo.</param>
public sealed record RecordingData(
    IReadOnlyList<long> T, IReadOnlyList<IReadOnlyList<double?>> Series, IReadOnlyList<ChannelStats?> Stats);

/// <summary>
/// Reduce una grabación larga para dibujarla: en cada tramo conserva el mínimo y el máximo (en su orden),
/// así los picos no desaparecen. Los huecos de lectura siguen siendo huecos.
/// </summary>
public static class Downsampler
{
    private const long GapMs = 2000;

    public static RecordingData Reduce(IReadOnlyList<StoredSample> samples, int channels, int points)
    {
        var t = new List<long>();
        var series = Enumerable.Range(0, channels).Select(_ => new List<double?>()).ToArray();

        void Add(long time, Func<int, double?> value)
        {
            t.Add(time);
            for (var c = 0; c < channels; c++)
            {
                series[c].Add(value(c));
            }
        }

        var stats = Enumerable.Range(0, channels).Select(c => Summarize(samples, c)).ToList();
        if (samples.Count == 0)
        {
            return new RecordingData(t, series, stats);
        }

        var reduce = samples.Count > points;
        var from = samples[0].TimeMs;
        var width = reduce ? Math.Max(1.0, (samples[^1].TimeMs - from + 1) / (double)Math.Max(1, points / 2)) : 0;

        var start = 0;
        while (start < samples.Count)
        {
            if (start > 0 && samples[start].TimeMs - samples[start - 1].TimeMs > GapMs)
            {
                Add(samples[start - 1].TimeMs + 1, _ => null);
            }

            var end = start + 1;
            if (reduce)
            {
                var bucket = (long)((samples[start].TimeMs - from) / width);
                while (end < samples.Count && (long)((samples[end].TimeMs - from) / width) == bucket
                       && samples[end].TimeMs - samples[end - 1].TimeMs <= GapMs)
                {
                    end++;
                }
            }

            if (end - start == 1)
            {
                var sample = samples[start];
                Add(sample.TimeMs, c => Value(sample, c));
            }
            else
            {
                var extremes = Enumerable.Range(0, channels).Select(c => Extremes(samples, start, end, c)).ToArray();
                Add(samples[start].TimeMs, c => extremes[c].First);
                Add(samples[end - 1].TimeMs, c => extremes[c].Second);
            }

            start = end;
        }

        return new RecordingData(t, series, stats);
    }

    private static ChannelStats? Summarize(IReadOnlyList<StoredSample> samples, int channel)
    {
        var values = samples.Select(s => Value(s, channel)).OfType<double>().ToList();
        return values.Count == 0
            ? null
            : new ChannelStats(values.Min(), Math.Round(values.Average(), 4), values.Max(), values.Count);
    }

    private static double? Value(StoredSample sample, int channel) =>
        channel < sample.Values.Length && float.IsFinite(sample.Values[channel])
            ? Math.Round((double)sample.Values[channel], 4)
            : null;

    private static (double? First, double? Second) Extremes(
        IReadOnlyList<StoredSample> samples, int start, int end, int channel)
    {
        double? min = null, max = null;
        int minAt = 0, maxAt = 0;
        for (var i = start; i < end; i++)
        {
            if (Value(samples[i], channel) is not { } value)
            {
                continue;
            }

            if (min is null || value < min)
            {
                (min, minAt) = (value, i);
            }

            if (max is null || value > max)
            {
                (max, maxAt) = (value, i);
            }
        }

        return minAt <= maxAt ? (min, max) : (max, min);
    }
}
