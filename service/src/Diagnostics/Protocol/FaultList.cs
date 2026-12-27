using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Estado de una avería. En la serie E son los bits 5 y 6; en la F se deduce de los de ISO 14229.</summary>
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

/// <param name="Protocol">Los mismos bits significan cosas distintas en cada generación.</param>
public readonly record struct FaultStatus(byte Raw, DiagnosticProtocol Protocol = DiagnosticProtocol.Kwp)
{
    private bool Uds => Protocol == DiagnosticProtocol.Uds;

    public FaultPresence Presence => Uds ? UdsPresence : (FaultPresence)((Raw >> 5) & 0x03);

    /// <summary>
    /// Bits de ISO 14229: 0 falla ahora, 2 pendiente, 3 confirmada, 6 sin comprobar en este ciclo. Como en la tabla
    /// <c>FARTTEXTE</c> de BMW, solo se da por presente si se ha comprobado en este ciclo de contacto.
    /// </summary>
    private FaultPresence UdsPresence
    {
        get
        {
            var failing = (Raw & 0x01) != 0 && (Raw & 0x40) == 0;
            var confirmed = (Raw & 0x08) != 0;
            return failing ? confirmed ? FaultPresence.Active : FaultPresence.Pending
                : (Raw & 0x2D) != 0 ? FaultPresence.Stored
                : FaultPresence.NotOccurred;
        }
    }

    /// <summary>
    /// Síntoma: los cuatro bits bajos en la serie E. 0 ninguno, 1 por encima del límite, 2 por debajo, 4 sin señal, 8 no
    /// plausible (tabla <c>FARTTEXTE</c> de BMW, la misma en todas las variantes). En la F no hay: va en el propio código.
    /// </summary>
    public byte Symptom => Uds ? (byte)0 : (byte)(Raw & 0x0F);

    public bool TestNotCompleted => (Raw & (Uds ? 0x40 : 0x10)) != 0;

    /// <summary>Esta avería puede encender un testigo. No dice si ahora está encendido.</summary>
    public bool WarningLamp => (Raw & 0x80) != 0;

    public bool IsPresent => Presence is FaultPresence.Pending or FaultPresence.Active;
}

public sealed record FaultEntry(int Code, FaultStatus Status);

public static class FaultList
{
    /// <summary>Respuesta a <c>18 02 FF FF</c>: <c>58</c>, número y 3 bytes por avería.</summary>
    public static IReadOnlyList<FaultEntry> DecodeFaults(ReadOnlySpan<byte> data) =>
        Decode(data, [0x58], "lista de averías");

    /// <summary>Respuesta a <c>22 20 00</c>: <c>62 20 00</c>, número y 3 bytes por entrada.</summary>
    public static IReadOnlyList<FaultEntry> DecodeInfoMemory(ReadOnlySpan<byte> data) =>
        Decode(data, [0x62, 0x20, 0x00], "memoria de información");

    /// <summary>Respuesta a <c>19 02 0C</c>: <c>59 02</c>, los bits de estado que admite y 4 bytes por avería.</summary>
    public static IReadOnlyList<FaultEntry> DecodeUdsFaults(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3 || data[0] != 0x59 || data[1] != 0x02)
        {
            throw new DecodeException("Respuesta no reconocida como lista de averías.");
        }

        return DecodeUds(data[3..], "lista de averías");
    }

    /// <summary>Respuesta a <c>22 20 00</c> en la serie F: <c>62 20 00</c> y 4 bytes por entrada, sin número.</summary>
    public static IReadOnlyList<FaultEntry> DecodeUdsInfoMemory(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3 || !data.StartsWith((ReadOnlySpan<byte>)[0x62, 0x20, 0x00]))
        {
            throw new DecodeException("Respuesta no reconocida como memoria de información.");
        }

        return DecodeUds(data[3..], "memoria de información");
    }

    private static List<FaultEntry> DecodeUds(ReadOnlySpan<byte> body, string what)
    {
        if (body.Length % 4 != 0)
        {
            throw new DecodeException($"La {what} trae {body.Length} bytes, que no son entradas de 4.");
        }

        var entries = new List<FaultEntry>(body.Length / 4);
        for (var i = 0; i < body.Length; i += 4)
        {
            entries.Add(new FaultEntry(
                (body[i] << 16) | (body[i + 1] << 8) | body[i + 2], new FaultStatus(body[i + 3], DiagnosticProtocol.Uds)));
        }

        return entries;
    }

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
            entries.Add(new FaultEntry((body[i] << 8) | body[i + 1], new FaultStatus(body[i + 2])));
        }

        return entries;
    }
}
