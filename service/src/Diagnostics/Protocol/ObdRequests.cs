namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Las únicas peticiones que se envían a un coche con adaptador OBD. Al motor, las lecturas de OBD-II (ISO 15031-5), que todo coche
/// con Euro 6 tiene que contestar; a las demás centralitas, UDS (ISO 14229) con los identificadores del grupo Volkswagen. Todas
/// leen.
/// </summary>
public static class ObdRequests
{
    /// <summary>La centralita del motor, con el número que le da el grupo Volkswagen.</summary>
    public const byte EngineAddress = 0x01;

    /// <summary>La pasarela, por la que pasa la diagnosis hacia las demás.</summary>
    public const byte GatewayAddress = 0x19;

    /// <summary>Lo que cabe en una petición de una sola trama, y lo más que obliga la norma a contestar de una vez.</summary>
    public const int MaxValues = 6;

    /// <summary>Qué valores tiene, de 32 en 32: <c>00</c>, <c>20</c>, <c>40</c>…</summary>
    public static byte[] Supported(byte page) => IsPage(page)
        ? [0x01, page]
        : throw new ArgumentException($"{page:X2} no es una página de valores.", nameof(page));

    /// <summary>Valores en vivo.</summary>
    public static byte[] Values(IReadOnlyList<byte> pids) => pids.Count is > 0 and <= MaxValues
        ? [0x01, .. pids]
        : throw new ArgumentException($"Entre 1 y {MaxValues} valores por petición.", nameof(pids));

    /// <summary>Testigo del motor y autocomprobaciones hechas desde el último borrado.</summary>
    public static byte[] Monitors => [0x01, 0x01];

    /// <summary>Averías confirmadas: las que encienden el testigo del motor.</summary>
    public static byte[] StoredFaults => [0x03];

    /// <summary>Averías vistas en este trayecto o en el anterior, sin confirmar.</summary>
    public static byte[] PendingFaults => [0x07];

    /// <summary>Averías que solo borra el propio coche, cuando comprueba que ya no están.</summary>
    public static byte[] PermanentFaults => [0x0A];

    /// <summary>Un dato de los que se guardaron al producirse una avería.</summary>
    public static byte[] FreezeFrame(byte pid) => [0x02, pid, 0x00];

    public static byte[] Vin => [0x09, 0x02];

    /// <summary>
    /// Identificador del programa del motor: 16 letras o más que no cambian. Sirve para medir el adaptador con respuestas largas.
    /// </summary>
    public static byte[] Calibration => [0x09, 0x04];

    public static byte[] PartNumber => [0x22, 0xF1, 0x87];

    public static byte[] SoftwareVersion => [0x22, 0xF1, 0x89];

    public static byte[] SystemName => [0x22, 0xF1, 0x97];

    /// <summary>
    /// Averías que fallan ahora, pendientes, confirmadas o que han fallado desde el último borrado. Sin esa máscara, algunas
    /// centralitas del grupo contestan con cientos de códigos que saben vigilar y nunca han fallado.
    /// </summary>
    public static byte[] ModuleFaults => [0x19, 0x02, FaultMask];

    public const byte FaultMask = 0x2D;

    /// <summary>Cuántas veces ha aparecido una avería y a qué kilometraje.</summary>
    public static byte[] FaultCounters(int code) => [0x19, 0x06, (byte)(code >> 16), (byte)(code >> 8), (byte)code, 0xFF];

    /// <summary>Si un valor no es una medida, sino la lista de los 32 siguientes.</summary>
    public static bool IsPage(byte pid) => (pid & 0x1F) == 0;

    /// <summary>
    /// Si es una de estas, con su forma exacta. No hay ninguna otra: la de borrar averías (<c>04</c>, <c>14</c>) y las de actuar
    /// (<c>08</c>, <c>2F</c>, <c>31</c>) no se reconocen, ni con el cierre de escrituras abierto.
    /// </summary>
    public static bool IsRead(ReadOnlySpan<byte> request) => request switch
    {
        [0x01, .. var pids] => pids.Length is > 0 and <= MaxValues,
        [0x02, _, 0x00] => true,
        [0x03] or [0x07] or [0x0A] => true,
        [0x09, 0x02 or 0x04] => true,
        [0x22, 0xF1, 0x87 or 0x89 or 0x97] => true,
        [0x19, 0x02, FaultMask] => true,
        [0x19, 0x06, _, _, _, 0xFF] => true,
        _ => false,
    };
}
