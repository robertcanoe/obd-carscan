namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Las únicas peticiones que la fuente de base de datos sabe enviar (anexo E del roadmap). No se
/// construye ninguna otra.
/// </summary>
public static class KwpRequests
{
    public static byte[] Identification => [0x1A, 0x80];

    public static byte[] Faults => [0x18, 0x02, 0xFF, 0xFF];

    public static byte[] InfoMemory => [0x22, 0x20, 0x00];

    public static byte[] ServiceIntervals => [0x22, 0x10, 0x01];

    public static byte[] Vin => [0x22, 0x10, 0x10];

    public static byte[] LiveReread => [0x2C, 0x10];

    public static byte[] ClearFaults => [0x14, 0xFF, 0xFF];

    public static byte[] FaultDetail(ushort code) => [0x17, (byte)(code >> 8), (byte)code];

    public static byte[] LiveDefine(IReadOnlyList<ushort> ids)
    {
        if (ids.Count is 0 or > MaxLiveParameters)
        {
            throw new ArgumentException($"Entre 1 y {MaxLiveParameters} parámetros por petición.", nameof(ids));
        }

        var request = new byte[2 + (ids.Count * 2)];
        request[0] = 0x2C;
        request[1] = 0x10;
        for (var i = 0; i < ids.Count; i++)
        {
            request[2 + (i * 2)] = (byte)(ids[i] >> 8);
            request[3 + (i * 2)] = (byte)ids[i];
        }

        return request;
    }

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
            // 57 00 es «sin detalle»: no repite el código.
            0x17 => data.Length >= 2 && (data[1] == 0 || (data.Length >= 4 && data[2] == request[1] && data[3] == request[2])),
            _ => true,
        };
    }

    /// <summary>Máximo de parámetros por petición (T-302).</summary>
    public const int MaxLiveParameters = 24;

    /// <summary>Dirección de la CAS, la única a la que se pide el bastidor.</summary>
    public const byte CasAddress = 0x40;

    /// <summary>Dirección de la electrónica del motor.</summary>
    public const byte EngineAddress = 0x12;

    /// <summary>La JBE: por ella pasa la diagnosis hacia las demás.</summary>
    public const byte GatewayAddress = 0x00;
}
