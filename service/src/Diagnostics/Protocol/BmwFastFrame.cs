namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Telegrama BMW-FAST: cabecera, destino, origen, datos y suma de comprobación.</summary>
public static class BmwFastFrame
{
    public const byte TesterAddress = 0xF1;

    /// <summary>Todas las centralitas de un serie E.</summary>
    public const byte FunctionalAddress = 0xEF;

    /// <summary>Todas las centralitas de un serie F (tabla <c>FUNKTIONALEADRESSE</c> de BMW).</summary>
    public const byte UdsFunctionalAddress = 0xDF;

    public static bool IsFunctional(byte address) => address is FunctionalAddress or UdsFunctionalAddress;

    /// <summary>La dirección con la que se pregunta a todas: la decide el protocolo de la petición.</summary>
    public static byte FunctionalFor(ReadOnlySpan<byte> request) =>
        request is [0x22, ..] ? UdsFunctionalAddress : FunctionalAddress;

    /// <summary>Telegrama a una centralita, sin la suma (la añade el motor).</summary>
    public static byte[] Physical(byte target, ReadOnlySpan<byte> data) => Build(0x80, target, TesterAddress, data);

    /// <summary>Telegrama a todas las centralitas, sin la suma. La dirección depende de la generación.</summary>
    public static byte[] Functional(ReadOnlySpan<byte> data)
    {
        if (data.Length > 0x3F)
        {
            throw new ArgumentException("Una petición funcional no puede superar 63 bytes.", nameof(data));
        }

        return Build(0xC0, FunctionalFor(data), TesterAddress, data);
    }

    /// <summary>Respuesta de una centralita, con la suma incluida. Lo usa el simulador.</summary>
    public static byte[] Response(byte source, ReadOnlySpan<byte> data)
    {
        var frame = Build(0x80, TesterAddress, source, data);
        return [.. frame, Checksum(frame)];
    }

    private static byte[] Build(byte format, byte target, byte source, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0 || data.Length > 0xFF)
        {
            throw new ArgumentException($"Longitud de datos no admitida: {data.Length}.", nameof(data));
        }

        var shortForm = data.Length <= 0x3F;
        var header = shortForm ? 3 : 4;
        var frame = new byte[header + data.Length];
        frame[0] = (byte)(format | (shortForm ? data.Length : 0));
        frame[1] = target;
        frame[2] = source;
        if (!shortForm)
        {
            frame[3] = (byte)data.Length;
        }

        data.CopyTo(frame.AsSpan(header));
        return frame;
    }

    public static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        byte sum = 0;
        foreach (var b in bytes)
        {
            sum += b;
        }

        return sum;
    }

    /// <summary>
    /// Separa un telegrama recibido (con suma). Comprueba la longitud y la suma: un telegrama que no
    /// cuadra se rechaza entero.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> frame, out byte target, out byte source, out byte[] data)
    {
        target = 0;
        source = 0;
        data = [];
        if (frame.Length < 5)
        {
            return false;
        }

        var length = frame[0] & 0x3F;
        var header = 3;
        if (length == 0)
        {
            length = frame[3];
            header = 4;
            if (length == 0)
            {
                if (frame.Length < 7)
                {
                    return false;
                }

                length = (frame[4] << 8) | frame[5];
                header = 6;
            }
        }

        if (length == 0 || frame.Length != header + length + 1)
        {
            return false;
        }

        if (Checksum(frame[..^1]) != frame[^1])
        {
            return false;
        }

        target = frame[1];
        source = frame[2];
        data = frame.Slice(header, length).ToArray();
        return true;
    }
}
