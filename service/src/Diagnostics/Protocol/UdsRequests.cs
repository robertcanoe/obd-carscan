namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Las únicas peticiones que se envían a un serie F (UDS, ISO 14229). Todas leen: las formas son las que describen los trabajos de
/// lectura de BMW y las que se ven en una grabación de un coche con el mismo protocolo.
/// </summary>
public static class UdsRequests
{
    /// <summary>Índice con el que se sabe qué variante de centralita es.</summary>
    public static byte[] Identification => [0x22, 0xF1, 0x50];

    public static byte[] Vin => [0x22, 0xF1, 0x90];

    /// <summary>
    /// Qué piezas y programas lleva (<c>SVK_LESEN</c>): unas decenas de bytes que no cambian. Sirve para medir el cable con respuestas
    /// largas.
    /// </summary>
    public static byte[] Assembly => [0x22, 0xF1, 0x01];

    /// <summary>Averías confirmadas o pendientes, como hace BMW.</summary>
    public static byte[] Faults => [0x19, 0x02, 0x0C];

    public static byte[] InfoMemory => [0x22, 0x20, 0x00];

    /// <summary>Lo que se guardó al producirse la avería: kilometraje, hora del coche y datos ambientales.</summary>
    public static byte[] FaultSnapshot(int code) => [0x19, 0x04, (byte)(code >> 16), (byte)(code >> 8), (byte)code, 0xFF];

    /// <summary>Cuántas veces ha aparecido.</summary>
    public static byte[] FaultCounters(int code) => [0x19, 0x06, (byte)(code >> 16), (byte)(code >> 8), (byte)code, 0xFF];

    /// <summary>Un valor en vivo.</summary>
    public static byte[] Value(ushort id) => [0x22, (byte)(id >> 8), (byte)id];

    /// <summary>
    /// Si un identificador está en el tramo donde las DDE de la serie F publican sus medidas (<c>4000</c> a <c>5FFF</c>). Fuera de
    /// él hay otras cosas, como los datos del inmovilizador.
    /// </summary>
    public static bool IsMeasurement(byte high) => high is >= 0x40 and <= 0x5F;

    /// <summary>La ZGW: por ella pasa la diagnosis hacia las demás, y guarda el bastidor.</summary>
    public const byte GatewayAddress = 0x10;
}
