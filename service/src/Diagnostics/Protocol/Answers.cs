namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Con qué telegrama se contesta cada petición.</summary>
public static class Answers
{
    /// <summary>
    /// Si una respuesta positiva es de esa petición: servicio + <c>0x40</c> y, en los servicios que lo repiten, el mismo
    /// identificador. Una rezagada de otra petición del mismo servicio no vale.
    /// </summary>
    public static bool IsAnswerTo(ReadOnlySpan<byte> request, ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty || data[0] != (byte)(request[0] + 0x40))
        {
            return false;
        }

        return request[0] switch
        {
            0x1A or 0x2C => data.Length >= 2 && data[1] == request[1],
            0x22 => data.Length >= 3 && data[1] == request[1] && data[2] == request[2],
            // OBD-II: si se piden varios valores, contesta con los que tiene.
            0x01 => data.Length >= 2 && request[1..].Contains(data[1]),
            0x02 => data.Length >= 3 && data[1] == request[1] && data[2] == request[2],
            0x09 => data.Length >= 2 && data[1] == request[1],
            // 57 00 es «sin detalle»: no repite el código.
            0x17 => data.Length >= 2 && (data[1] == 0 || (data.Length >= 4 && data[2] == request[1] && data[3] == request[2])),
            // El detalle de una avería repite su código.
            0x19 => data.Length >= 2 && data[1] == request[1]
                && (request.Length < 5 || (data.Length >= 5 && data[2..5].SequenceEqual(request[2..5]))),
            _ => true,
        };
    }

    /// <summary>Preguntar a todas las centralitas a la vez quién es cada una: lo único que se les pregunta a todas.</summary>
    public static bool IsIdentification(ReadOnlySpan<byte> request) => request is [0x1A, 0x80] or [0x22, 0xF1, 0x50];
}
