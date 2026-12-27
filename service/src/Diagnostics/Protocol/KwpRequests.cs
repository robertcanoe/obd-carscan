namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Las únicas peticiones que se envían a un serie E (KWP2000). No se construye ninguna otra.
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

    public static byte[] FaultDetail(int code) => [0x17, (byte)(code >> 8), (byte)code];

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

    /// <summary>Máximo de parámetros por petición (T-302).</summary>
    public const int MaxLiveParameters = 24;

    /// <summary>Dirección de la CAS, la única a la que se pide el bastidor.</summary>
    public const byte CasAddress = 0x40;

    /// <summary>Dirección de la electrónica del motor.</summary>
    public const byte EngineAddress = 0x12;

    /// <summary>La JBE: por ella pasa la diagnosis hacia las demás.</summary>
    public const byte GatewayAddress = 0x00;
}
