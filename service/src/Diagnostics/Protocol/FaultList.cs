using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Estado de una avería. En la serie E son los bits 5 y 6; en la F y en el grupo Volkswagen se deduce de los de ISO 14229; en OBD-II,
/// de las listas en las que sale.
/// </summary>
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
    /// <summary>
    /// OBD-II no da un byte de estado: lo que se sabe de una avería es en qué listas sale. Se guarda con los bits de ISO 14229 que dicen
    /// lo mismo, confirmada (servicio 03) y pendiente (07)…
    /// </summary>
    public const byte ObdConfirmed = 0x08;

    public const byte ObdPending = 0x04;

    /// <summary>…y con uno propio para las permanentes (0A).</summary>
    public const byte ObdPermanent = 0x02;

    private bool Uds => Protocol is DiagnosticProtocol.Uds or DiagnosticProtocol.Vag;

    private bool Obd => Protocol == DiagnosticProtocol.Obd;

    public FaultPresence Presence => Obd ? ObdPresence : Uds ? UdsPresence : (FaultPresence)((Raw >> 5) & 0x03);

    /// <summary>
    /// Pendiente es que ha fallado en este trayecto o en el anterior: si además está confirmada, sigue ahí. De una solo confirmada no se
    /// sabe si ahora falla.
    /// </summary>
    private FaultPresence ObdPresence => (Raw & (ObdConfirmed | ObdPending)) switch
    {
        ObdConfirmed | ObdPending => FaultPresence.Active,
        ObdPending => FaultPresence.Pending,
        ObdConfirmed => FaultPresence.Stored,
        _ => (Raw & ObdPermanent) != 0 ? FaultPresence.Stored : FaultPresence.NotOccurred,
    };

    /// <summary>Solo la quita el propio coche, cuando comprueba que ya no está. Solo se sabe en OBD-II.</summary>
    public bool Permanent => Obd && (Raw & ObdPermanent) != 0;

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
    public byte Symptom => Protocol == DiagnosticProtocol.Kwp ? (byte)(Raw & 0x0F) : (byte)0;

    public bool TestNotCompleted => !Obd && (Raw & (Uds ? 0x40 : 0x10)) != 0;

    /// <summary>
    /// Esta avería puede encender un testigo. No dice si ahora está encendido. En OBD-II lo hacen todas las confirmadas: es lo que la
    /// norma llama así.
    /// </summary>
    public bool WarningLamp => (Raw & (Obd ? ObdConfirmed : 0x80)) != 0;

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

    /// <summary>Respuesta a <c>19 02 xx</c>: <c>59 02</c>, los bits de estado que admite y 4 bytes por avería.</summary>
    public static IReadOnlyList<FaultEntry> DecodeUdsFaults(
        ReadOnlySpan<byte> data, DiagnosticProtocol protocol = DiagnosticProtocol.Uds)
    {
        if (data.Length < 3 || data[0] != 0x59 || data[1] != 0x02)
        {
            throw new DecodeException("Respuesta no reconocida como lista de averías.");
        }

        return DecodeUds(data[3..], "lista de averías", protocol);
    }

    /// <summary>Respuesta a <c>22 20 00</c> en la serie F: <c>62 20 00</c> y 4 bytes por entrada, sin número.</summary>
    public static IReadOnlyList<FaultEntry> DecodeUdsInfoMemory(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3 || !data.StartsWith((ReadOnlySpan<byte>)[0x62, 0x20, 0x00]))
        {
            throw new DecodeException("Respuesta no reconocida como memoria de información.");
        }

        return DecodeUds(data[3..], "memoria de información", DiagnosticProtocol.Uds);
    }

    private static List<FaultEntry> DecodeUds(ReadOnlySpan<byte> body, string what, DiagnosticProtocol protocol)
    {
        if (body.Length % 4 != 0)
        {
            throw new DecodeException($"La {what} trae {body.Length} bytes, que no son entradas de 4.");
        }

        var entries = new List<FaultEntry>(body.Length / 4);
        for (var i = 0; i < body.Length; i += 4)
        {
            entries.Add(new FaultEntry(
                (body[i] << 16) | (body[i + 1] << 8) | body[i + 2], new FaultStatus(body[i + 3], protocol)));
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
