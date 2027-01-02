using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Las respuestas de OBD-II (ISO 15031-5) sobre CAN.</summary>
public static class ObdData
{
    /// <summary>Averías que dan los servicios 03, 07 y 0A: número y dos bytes por cada una.</summary>
    /// <param name="service">El de la petición.</param>
    public static IReadOnlyList<int> Codes(ReadOnlySpan<byte> data, byte service)
    {
        if (data.Length < 2 || data[0] != service + 0x40)
        {
            throw new DecodeException("Respuesta no reconocida como lista de averías.");
        }

        var count = data[1];
        var body = data[2..];
        // Algunas centralitas rellenan con ceros lo que sobra de la última trama.
        if (body.Length < count * 2 || body[(count * 2)..].ContainsAnyExcept((byte)0))
        {
            throw new DecodeException($"La lista anuncia {count} averías, pero trae {body.Length} bytes.");
        }

        var codes = new List<int>(count);
        for (var i = 0; i < count * 2; i += 2)
        {
            if (((body[i] << 8) | body[i + 1]) is not 0 and var code)
            {
                codes.Add(code);
            }
        }

        return codes;
    }

    /// <summary>Los valores que tiene de una página de 32, según el mapa de bits de su respuesta.</summary>
    /// <param name="more">Si hay otra página después: es el último de la lista.</param>
    public static IReadOnlyList<byte> Supported(ReadOnlySpan<byte> data, byte page, out bool more)
    {
        if (data.Length < 6 || data[0] != 0x41 || data[1] != page)
        {
            throw new DecodeException("Respuesta no reconocida como lista de valores.");
        }

        var pids = new List<byte>();
        for (var bit = 0; bit < 32; bit++)
        {
            if ((data[2 + (bit / 8)] & (0x80 >> (bit % 8))) != 0)
            {
                pids.Add((byte)(page + bit + 1));
            }
        }

        more = page < 0xE0 && pids.Contains((byte)(page + 0x20));
        return pids;
    }

    /// <summary>Los bytes de cada valor de una respuesta con varios. Vienen seguidos y sin separar: hay que saber cuánto ocupan.</summary>
    /// <exception cref="DecodeException">Hay algo que no se ha pedido, o no cuadra la longitud.</exception>
    public static IReadOnlyDictionary<byte, byte[]> Values(ReadOnlySpan<byte> data, IReadOnlyCollection<byte> requested)
    {
        if (data.Length < 2 || data[0] != 0x41)
        {
            throw new DecodeException("Respuesta no reconocida como valores en vivo.");
        }

        var values = new Dictionary<byte, byte[]>();
        var rest = data[1..];
        while (rest.Length > 0)
        {
            var pid = rest[0];
            if (!requested.Contains(pid) || values.ContainsKey(pid))
            {
                // Relleno de la última trama.
                if (values.Count > 0 && !rest.ContainsAnyExcept((byte)0))
                {
                    break;
                }

                throw new DecodeException($"Ha llegado el valor {pid:X2}, que no se había pedido.");
            }

            var length = ObdValues.Length(pid);
            if (length == 0 || rest.Length < 1 + length)
            {
                throw new DecodeException($"El valor {pid:X2} se corta a la mitad.");
            }

            values[pid] = rest.Slice(1, length).ToArray();
            rest = rest[(1 + length)..];
        }

        return values;
    }

    /// <summary>Un dato de los que se guardaron al producirse una avería: el identificador, la ocasión y sus bytes.</summary>
    public static byte[] FreezeFrame(ReadOnlySpan<byte> data, byte pid)
    {
        if (data.Length < 4 || data[0] != 0x42 || data[1] != pid || data[2] != 0)
        {
            throw new DecodeException("Respuesta no reconocida como dato guardado.");
        }

        return data[3..].ToArray();
    }

    /// <summary>Un texto del servicio 09: el identificador, cuántos hay y sus letras, rellenadas con ceros.</summary>
    public static string Text(ReadOnlySpan<byte> data, byte kind)
    {
        if (data.Length < 4 || data[0] != 0x49 || data[1] != kind)
        {
            throw new DecodeException("Respuesta no reconocida como texto de identificación.");
        }

        return Printable(data[3..]);
    }

    /// <summary>Un texto de identificación por UDS (<c>62 F1 xx</c>).</summary>
    public static string UdsText(ReadOnlySpan<byte> data, byte low)
    {
        if (data.Length < 4 || data[0] != 0x62 || data[1] != 0xF1 || data[2] != low)
        {
            throw new DecodeException("Respuesta no reconocida como texto de identificación.");
        }

        return Printable(data[3..]);
    }

    /// <summary>Letras, cifras y signos corrientes; lo demás es relleno.</summary>
    private static string Printable(ReadOnlySpan<byte> bytes)
    {
        var text = new System.Text.StringBuilder(bytes.Length);
        foreach (var b in bytes)
        {
            text.Append(b is >= 0x20 and < 0x7F ? (char)b : ' ');
        }

        return string.Join(' ', text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>El valor de un parámetro, dentro de los bytes de su identificador.</summary>
    /// <returns>Null si ese dato no lo da: hay identificadores que dicen con un bit cuáles de sus partes tienen.</returns>
    public static LiveValue? Value(ParameterDefinition parameter, ReadOnlySpan<byte> bytes)
    {
        if (parameter.SupportBit is { } bit && (bytes.IsEmpty || (bytes[0] & (1 << bit)) == 0))
        {
            return null;
        }

        if (parameter.Size == 0 || bytes.Length < parameter.Position + parameter.Size)
        {
            throw new DecodeException($"{parameter.Name}: faltan bytes.");
        }

        var raw = RawValue.Read(bytes.Slice(parameter.Position, parameter.Size), parameter.Signed, parameter.LittleEndian);
        return new LiveValue(parameter, raw, parameter.Scale(raw));
    }
}
