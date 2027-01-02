using System.Globalization;
using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Los valores en vivo de OBD-II (ISO 15031-5, servicio 01) que puede dar un motor de gasolina, con su escala y un nombre propio. No
/// dice cuáles tiene un coche: eso se le pregunta a él, y solo se piden esos.
/// </summary>
/// <remarks>
/// Los nombres técnicos llevan el identificador de la norma y, si trae varias medidas, las letras de sus bytes: <c>PID_24_AB</c>. Las
/// presiones de aire se dan en hPa y las de combustible en bar, como en los demás coches.
/// </remarks>
public static class ObdValues
{
    public const string Speed = "PID_0D";
    public const string EngineSpeed = "PID_0C";
    public const string Voltage = "PID_42";
    public const string Odometer = "PID_A6";

    private const string U8 = "unsigned char";
    private const string U16 = "unsigned int";
    private const string U32 = "unsigned long";

    /// <summary>
    /// Bytes que ocupa cada identificador. Hacen falta todos los que se sepan, también los que no se enseñan: en una respuesta con
    /// varios valores vienen seguidos, sin nada que los separe.
    /// </summary>
    private static readonly Dictionary<byte, int> Lengths = new()
    {
        [0x01] = 4, [0x02] = 2, [0x03] = 2, [0x04] = 1, [0x05] = 1, [0x06] = 1, [0x07] = 1, [0x0A] = 1, [0x0B] = 1, [0x0C] = 2,
        [0x0D] = 1, [0x0E] = 1, [0x0F] = 1, [0x10] = 2, [0x11] = 1, [0x12] = 1, [0x13] = 1, [0x14] = 2, [0x15] = 2, [0x1C] = 1,
        [0x1D] = 1, [0x1E] = 1, [0x1F] = 2, [0x21] = 2, [0x22] = 2, [0x23] = 2, [0x24] = 4, [0x25] = 4, [0x2C] = 1, [0x2D] = 1,
        [0x2E] = 1, [0x2F] = 1, [0x30] = 1, [0x31] = 2, [0x32] = 2, [0x33] = 1, [0x34] = 4, [0x35] = 4, [0x3C] = 2, [0x3E] = 2,
        [0x41] = 4, [0x42] = 2, [0x43] = 2, [0x44] = 2, [0x45] = 1, [0x46] = 1, [0x47] = 1, [0x48] = 1, [0x49] = 1, [0x4A] = 1,
        [0x4B] = 1, [0x4C] = 1, [0x4D] = 2, [0x4E] = 2, [0x4F] = 4, [0x50] = 4, [0x51] = 1, [0x52] = 1, [0x53] = 2, [0x54] = 2,
        [0x55] = 1, [0x56] = 1, [0x59] = 2, [0x5A] = 1, [0x5C] = 1, [0x5D] = 2, [0x5E] = 2, [0x61] = 1, [0x62] = 1, [0x63] = 2,
        [0x67] = 3, [0x68] = 7, [0x6D] = 11, [0x6F] = 3, [0x70] = 10, [0x72] = 5, [0x73] = 5, [0x74] = 5, [0x77] = 5, [0x8E] = 1,
        [0xA6] = 4,
    };

    /// <summary>Todos los que la aplicación sabe interpretar.</summary>
    public static IReadOnlyList<ParameterDefinition> All { get; } =
    [
        Value(0x04, U8, "%", 100, 255, 0, "Carga del motor"),
        Value(0x05, U8, "°C", 1, 1, -40, "Temperatura del refrigerante"),
        Value(0x06, U8, "%", 100, 128, -100, "Ajuste de mezcla a corto plazo"),
        Value(0x07, U8, "%", 100, 128, -100, "Ajuste de mezcla a largo plazo"),
        Value(0x0B, U8, "hPa", 10, 1, 0, "Presión en el colector de admisión"),
        Value(0x0C, U16, "rpm", 1, 4, 0, "Régimen del motor"),
        Value(0x0D, U8, "km/h", 1, 1, 0, "Velocidad"),
        Value(0x0E, U8, "° cigüeñal", 1, 2, -64, "Avance del encendido"),
        Value(0x0F, U8, "°C", 1, 1, -40, "Temperatura del aire de admisión"),
        Value(0x10, U16, "g/s", 1, 100, 0, "Masa de aire"),
        Value(0x11, U8, "%", 100, 255, 0, "Posición de la mariposa"),
        Value(0x14, U8, "V", 1, 200, 0, "Sonda lambda antes del catalizador", bytes: "A"),
        Value(0x15, U8, "V", 1, 200, 0, "Sonda lambda después del catalizador", bytes: "A"),
        Value(0x1F, U16, "s", 1, 1, 0, "Tiempo desde el arranque"),
        Value(0x21, U16, "km", 1, 1, 0, "Distancia con el testigo del motor encendido"),
        Value(0x23, U16, "bar", 1, 10, 0, "Presión de la gasolina en el raíl"),
        Value(0x24, U16, null, 1, 32768, 0, "Lambda antes del catalizador", bytes: "AB"),
        Value(0x24, U16, "V", 1, 8192, 0, "Tensión de la sonda lambda anterior", bytes: "CD", position: 2),
        Value(0x2C, U8, "%", 100, 255, 0, "Recirculación de gases (EGR) pedida"),
        Value(0x2D, U8, "%", 100, 128, -100, "Error de la recirculación de gases (EGR)"),
        Value(0x2E, U8, "%", 100, 255, 0, "Purga de los vapores del depósito"),
        Value(0x2F, U8, "%", 100, 255, 0, "Nivel de combustible"),
        Value(0x30, U8, null, 1, 1, 0, "Calentamientos del motor desde el último borrado de averías"),
        Value(0x31, U16, "km", 1, 1, 0, "Distancia desde el último borrado de averías"),
        Value(0x33, U8, "hPa", 10, 1, 0, "Presión atmosférica"),
        Value(0x34, U16, null, 1, 32768, 0, "Lambda antes del catalizador (sonda de banda ancha)", bytes: "AB"),
        Value(0x34, U16, "mA", 1, 256, -128, "Corriente de la sonda lambda anterior", bytes: "CD", position: 2),
        Value(0x3C, U16, "°C", 1, 10, -40, "Temperatura del catalizador"),
        Value(0x3E, U16, "°C", 1, 10, -40, "Temperatura del catalizador, segundo punto"),
        Value(0x42, U16, "V", 1, 1000, 0, "Tensión en la centralita del motor"),
        Value(0x43, U16, "%", 100, 255, 0, "Carga absoluta"),
        Value(0x44, U16, null, 1, 32768, 0, "Lambda pedida"),
        Value(0x45, U8, "%", 100, 255, 0, "Mariposa, posición relativa"),
        Value(0x46, U8, "°C", 1, 1, -40, "Temperatura exterior"),
        Value(0x47, U8, "%", 100, 255, 0, "Mariposa, segundo sensor"),
        Value(0x48, U8, "%", 100, 255, 0, "Mariposa, tercer sensor"),
        Value(0x49, U8, "%", 100, 255, 0, "Pedal del acelerador"),
        Value(0x4A, U8, "%", 100, 255, 0, "Pedal del acelerador, segundo sensor"),
        Value(0x4C, U8, "%", 100, 255, 0, "Mariposa, posición pedida"),
        Value(0x4D, U16, "min", 1, 1, 0, "Tiempo con el testigo del motor encendido"),
        Value(0x4E, U16, "min", 1, 1, 0, "Tiempo desde el último borrado de averías"),
        Value(0x55, U8, "%", 100, 128, -100, "Ajuste a corto plazo de la sonda posterior"),
        Value(0x56, U8, "%", 100, 128, -100, "Ajuste a largo plazo de la sonda posterior"),
        Value(0x59, U16, "bar", 1, 10, 0, "Presión absoluta de la gasolina en el raíl"),
        Value(0x5A, U8, "%", 100, 255, 0, "Pedal del acelerador, posición relativa"),
        Value(0x5C, U8, "°C", 1, 1, -40, "Temperatura del aceite"),
        Value(0x5E, U16, "l/h", 1, 20, 0, "Consumo"),
        Value(0x61, U8, "%", 1, 1, -125, "Par pedido por el conductor"),
        Value(0x62, U8, "%", 1, 1, -125, "Par del motor"),
        Value(0x63, U16, "Nm", 1, 1, 0, "Par de referencia del motor"),
        Value(0x67, U8, "°C", 1, 1, -40, "Temperatura del refrigerante, primer sensor", bytes: "B", position: 1, support: 0),
        Value(0x67, U8, "°C", 1, 1, -40, "Temperatura del refrigerante, segundo sensor", bytes: "C", position: 2, support: 1),
        Value(0x68, U8, "°C", 1, 1, -40, "Temperatura del aire de admisión, primer sensor", bytes: "B", position: 1, support: 0),
        Value(0x68, U8, "°C", 1, 1, -40, "Temperatura del aire de admisión, segundo sensor", bytes: "C", position: 2, support: 1),
        Value(0x6D, U16, "bar", 1, 10, 0, "Presión de la gasolina en el raíl, pedida", bytes: "BC", position: 1, support: 0),
        Value(0x6D, U16, "bar", 1, 10, 0, "Presión de la gasolina en el raíl, medida", bytes: "DE", position: 3, support: 1),
        Value(0x6D, U8, "°C", 1, 1, -40, "Temperatura de la gasolina en el raíl", bytes: "F", position: 5, support: 2),
        Value(0x6F, U8, "hPa", 10, 1, 0, "Presión a la entrada del turbo", bytes: "B", position: 1, support: 0),
        Value(0x70, U16, "hPa", 10, 32, 0, "Presión del turbo, pedida", bytes: "BC", position: 1, support: 0),
        Value(0x70, U16, "hPa", 10, 32, 0, "Presión del turbo, medida", bytes: "DE", position: 3, support: 1),
        Value(0x72, U8, "%", 100, 255, 0, "Válvula de descarga del turbo, pedida", bytes: "B", position: 1, support: 0),
        Value(0x72, U8, "%", 100, 255, 0, "Válvula de descarga del turbo, medida", bytes: "C", position: 2, support: 1),
        Value(0x73, U16, "hPa", 1, 10, 0, "Presión de escape", bytes: "BC", position: 1, support: 0),
        Value(0x74, U16, "rpm", 10, 1, 0, "Régimen del turbo", bytes: "BC", position: 1, support: 0),
        Value(0x77, U8, "°C", 1, 1, -40, "Temperatura del aire tras el intercooler", bytes: "B", position: 1, support: 0),
        Value(0x8E, U8, "%", 1, 1, -125, "Par de rozamiento del motor"),
        Value(0xA6, U32, "km", 1, 10, 0, "Kilometraje"),
    ];

    /// <summary>Lo que se busca entre los datos guardados al producirse una avería, por este orden.</summary>
    public static IReadOnlyList<byte> FreezeFrame { get; } =
    [
        0x0D, 0x0C, 0x04, 0x05, 0x0F, 0x0B, 0x11, 0x06, 0x07, 0x44, 0x23, 0x42, 0x46, 0x33, 0x1F,
    ];

    /// <summary>Los bytes que ocupa un identificador, o 0 si no se sabe.</summary>
    public static int Length(byte pid) => ObdRequests.IsPage(pid) ? 4 : Lengths.GetValueOrDefault(pid);

    /// <summary>El identificador de la norma al que pertenece un parámetro.</summary>
    public static byte Pid(ParameterDefinition parameter) => (byte)parameter.Id;

    private static ParameterDefinition Value(
        byte pid, string type, string? unit, double multiplier, double divisor, double offset, string label, string? bytes = null,
        int position = 0, int? support = null) => new(
            string.Create(CultureInfo.InvariantCulture, $"PID_{pid:X2}{(bytes is null ? "" : "_" + bytes)}"),
            pid, type, LittleEndian: false, unit, multiplier, divisor, offset, label)
        {
            Position = position,
            SupportBit = support,
        };
}
