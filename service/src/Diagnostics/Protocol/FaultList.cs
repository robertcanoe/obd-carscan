namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Estado de una avería, según los bits 5 y 6.</summary>
public enum FaultPresence
{
    /// <summary><c>00</c>: aún no se ha producido.</summary>
    NotOccurred = 0,
    /// <summary><c>01</c>: guardada, no presente ahora (histórica).</summary>
    Stored = 1,
    /// <summary><c>10</c>: presente, todavía sin guardar (pendiente).</summary>
    Pending = 2,
    /// <summary><c>11</c>: presente y guardada (actual).</summary>
    Active = 3,
}

public readonly record struct FaultStatus(byte Raw)
{
    public FaultPresence Presence => (FaultPresence)((Raw >> 5) & 0x03);

    /// <summary>
    /// Síntoma: los cuatro bits bajos. 0 ninguno, 1 por encima del límite, 2 por debajo, 4 sin señal, 8 no
    /// plausible (tabla <c>FARTTEXTE</c> de BMW, la misma en todas las variantes).
    /// </summary>
    public byte Symptom => (byte)(Raw & 0x0F);

    public bool TestNotCompleted => (Raw & 0x10) != 0;

    /// <summary>Esta avería puede encender un testigo. No dice si ahora está encendido.</summary>
    public bool WarningLamp => (Raw & 0x80) != 0;

    public bool IsPresent => Presence is FaultPresence.Pending or FaultPresence.Active;
}

public sealed record FaultEntry(ushort Code, FaultStatus Status);

public static class FaultList
{
    /// <summary>Respuesta a <c>18 02 FF FF</c>: <c>58</c>, número y 3 bytes por avería.</summary>
    public static IReadOnlyList<FaultEntry> DecodeFaults(ReadOnlySpan<byte> data) =>
        Decode(data, [0x58], "lista de averías");

    /// <summary>Respuesta a <c>22 20 00</c>: <c>62 20 00</c>, número y 3 bytes por entrada.</summary>
    public static IReadOnlyList<FaultEntry> DecodeInfoMemory(ReadOnlySpan<byte> data) =>
        Decode(data, [0x62, 0x20, 0x00], "memoria de información");

    private static List<FaultEntry> Decode(ReadOnlySpan<byte> data, ReadOnlySpan<byte> prefix, string what)
    {
        if (data.Length < prefix.Length + 1 || !data.StartsWith(prefix))
        {
            throw new DecodeException($"Respuesta no reconocida como {what}.");
        }

        var count = data[prefix.Length];
        var body = data[(prefix.Length + 1)..];
        if (body.Length != count * 3)
        {
            throw new DecodeException(
                $"La {what} anuncia {count} entradas, pero trae {body.Length} bytes en lugar de {count * 3}.");
        }

        var entries = new List<FaultEntry>(count);
        for (var i = 0; i < body.Length; i += 3)
        {
            entries.Add(new FaultEntry((ushort)((body[i] << 8) | body[i + 1]), new FaultStatus(body[i + 2])));
        }

        return entries;
    }
}
