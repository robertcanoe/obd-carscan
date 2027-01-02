using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.CableSimulator;

/// <summary>Lo que contesta el motor del Škoda inventado a la norma OBD-II: valores verosímiles de un 1.2 TSI al ralentí.</summary>
internal static class DemoObd
{
    /// <summary>Cuánto vale cada parámetro, por su nombre y en su unidad.</summary>
    private static readonly Dictionary<string, double> Idle = new(StringComparer.Ordinal)
    {
        ["PID_04"] = 21, ["PID_05"] = 90, ["PID_06"] = 2.3, ["PID_07"] = 12.5, ["PID_0B"] = 340, ["PID_0C"] = 760, ["PID_0D"] = 0,
        ["PID_0E"] = 4, ["PID_0F"] = 27, ["PID_11"] = 13, ["PID_15_A"] = 0.68, ["PID_1F"] = 640, ["PID_21"] = 84, ["PID_23"] = 62,
        ["PID_2E"] = 18, ["PID_2F"] = 46, ["PID_30"] = 31, ["PID_31"] = 1260, ["PID_33"] = 1000, ["PID_34_AB"] = 1, ["PID_34_CD"] = 0,
        ["PID_3C"] = 410, ["PID_42"] = 14.1, ["PID_43"] = 20, ["PID_44"] = 1, ["PID_45"] = 3, ["PID_46"] = 16, ["PID_47"] = 14,
        ["PID_49"] = 15, ["PID_4A"] = 15, ["PID_4C"] = 4,
    };

    /// <summary>Con el motor parado.</summary>
    private static readonly Dictionary<string, double> Stopped = new(StringComparer.Ordinal)
    {
        ["PID_04"] = 0, ["PID_06"] = 0, ["PID_0B"] = 1000, ["PID_0C"] = 0, ["PID_0E"] = 0, ["PID_1F"] = 0, ["PID_23"] = 41, ["PID_2E"] = 0,
        ["PID_42"] = 12.5, ["PID_43"] = 0,
    };

    /// <summary>La tensión que pone un cargador con el motor parado.</summary>
    private const double Charging = 13.6;

    /// <summary>Lo que se guardó al producirse la avería: subiendo una cuesta.</summary>
    private static readonly Dictionary<string, double> Frozen = new(StringComparer.Ordinal)
    {
        ["PID_04"] = 74, ["PID_05"] = 92, ["PID_06"] = 9.4, ["PID_07"] = 18.8, ["PID_0B"] = 1310, ["PID_0C"] = 2450, ["PID_0D"] = 83,
        ["PID_0F"] = 31, ["PID_11"] = 46, ["PID_1F"] = 1420, ["PID_42"] = 14.0, ["PID_46"] = 12,
    };

    /// <summary>Los que se mueven solos, y cuánto.</summary>
    private static readonly Dictionary<string, double> Moves = new(StringComparer.Ordinal)
    {
        ["PID_04"] = 1.5, ["PID_06"] = 2.3, ["PID_0B"] = 10, ["PID_0C"] = 18, ["PID_0E"] = 1.5, ["PID_15_A"] = 0.08, ["PID_23"] = 1.5,
        ["PID_34_AB"] = 0.02, ["PID_42"] = 0.05, ["PID_43"] = 1.2,
    };

    private static readonly HashSet<byte> Live = Pids(Idle.Keys);

    private static readonly HashSet<byte> Saved = Pids(Frozen.Keys);

    /// <summary>La respuesta a una petición de valores: los que tiene, seguidos.</summary>
    /// <param name="own">Lo que vale en este coche, por encima de lo de cualquiera.</param>
    public static byte[]? Values(
        ReadOnlySpan<byte> pids, double seconds, bool engineRunning, bool chargerConnected, IReadOnlyDictionary<string, double> own,
        byte monitors)
    {
        var wave = Math.Sin(seconds * 1.7);
        double Parked(string name, double still) => chargerConnected && name == ObdValues.Voltage ? Charging : still;
        var answer = new List<byte> { 0x41 };
        foreach (var pid in pids)
        {
            if (ObdRequests.IsPage(pid))
            {
                if (Page(Live, pid) is { } page)
                {
                    answer.AddRange([pid, .. page]);
                }
            }
            else if (pid == 0x01)
            {
                // El testigo y cuántas averías; los demás bits dicen qué autocomprobaciones tiene.
                answer.AddRange([0x01, monitors, 0x07, 0xE5, 0x00]);
            }
            else if (Live.Contains(pid))
            {
                answer.Add(pid);
                answer.AddRange(Encode(pid, name => own.TryGetValue(name, out var here) ? here
                    : (!engineRunning && Stopped.TryGetValue(name, out var still) ? Parked(name, still)
                        : Idle[name] + (engineRunning ? Moves.GetValueOrDefault(name) * wave : 0))));
            }
        }

        return answer.Count > 1 ? [.. answer] : null;
    }

    public static byte[]? FreezeFrame(byte pid) => ObdRequests.IsPage(pid) ? Page(Saved, pid)
        : Saved.Contains(pid) ? Encode(pid, name => Frozen[name])
        : null;

    private static HashSet<byte> Pids(IEnumerable<string> names) =>
        [.. names.Select(n => ObdValues.Pid(ObdValues.All.First(p => p.Name == n)))];

    /// <summary>El mapa de bits de 32 identificadores, o null si no hay ninguno en esa página ni después.</summary>
    private static byte[]? Page(HashSet<byte> available, byte page)
    {
        if (page > 0 && !available.Any(p => p > page))
        {
            return null;
        }

        var bits = new byte[4];
        foreach (var index in available.Append((byte)0x01).Where(p => p > page && p < page + 0x20).Select(p => p - page - 1)
            .Concat(page < 0xE0 && available.Any(p => p > page + 0x20) ? [31] : Array.Empty<int>()))
        {
            bits[index / 8] |= (byte)(0x80 >> (index % 8));
        }

        return bits;
    }

    private static byte[] Encode(byte pid, Func<string, double> value)
    {
        var bytes = new byte[ObdValues.Length(pid)];
        foreach (var p in ObdValues.All.Where(p => ObdValues.Pid(p) == pid && Idle.ContainsKey(p.Name)))
        {
            var raw = (long)Math.Round((value(p.Name) - p.Offset) * p.Divisor / p.Multiplier);
            raw = Math.Clamp(raw, 0, (1L << (8 * p.Size)) - 1);
            for (var i = 0; i < p.Size; i++)
            {
                bytes[p.Position + i] = (byte)(raw >> (8 * (p.Size - 1 - i)));
            }
        }

        return bytes;
    }
}
