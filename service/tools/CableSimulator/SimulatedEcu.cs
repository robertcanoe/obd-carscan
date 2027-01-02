using System.Collections.Concurrent;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.CableSimulator;

/// <summary>Una avería de una centralita simulada.</summary>
public sealed class SimulatedFault(int code, byte status)
{
    public int Code { get; } = code;

    public byte Status { get; set; } = status;

    /// <summary>Serie E: respuesta completa a <c>17 xxxx</c>; si falta, se sintetiza con el perfil.</summary>
    public byte[]? Detail { get; set; }

    /// <summary>Sigue presente: vuelve a aparecer después de borrar.</summary>
    public bool ReturnsAfterClear { get; set; }

    public int MileageKm { get; set; } = 182_000;

    /// <summary>Cuántas veces ha aparecido.</summary>
    public byte Frequency { get; set; } = 3;

    /// <summary>Contador de olvido en la serie E; ciclos seguidos sin repetirse en la F.</summary>
    public byte Counter { get; set; } = 40;

    /// <summary>Serie F: qué datos guardó, además de los comunes. Los que su variante no describa no se envían.</summary>
    public IReadOnlyList<ushort> Saved { get; init; } = [];

    /// <summary>Serie F: 1 próxima visita al taller, 2 próxima parada, 4 de inmediato; 0 si no pide nada.</summary>
    public byte Urgency { get; init; }
}

/// <summary>
/// Una centralita simulada. En la serie E contesta a las peticiones del anexo E y al borrado (<c>14 FF FF</c>); en la F, a las
/// lecturas UDS; en el Škoda, el motor contesta a la norma OBD-II y las demás a UDS. Cualquier otra cosa la rechaza, como haría una
/// real con un servicio que no admite.
/// </summary>
public sealed class SimulatedEcu(byte address, byte[]? identification)
{
    private List<ushort>? _liveDefinition;

    public byte Address { get; } = address;

    /// <summary>De qué generación es: qué preguntas entiende.</summary>
    public DiagnosticProtocol Protocol { get; init; }

    public byte[]? Identification { get; set; } = identification;

    public List<SimulatedFault> Faults { get; } = [];

    public List<(int Code, byte Status)> InfoMemory { get; } = [];

    /// <summary>Respuesta completa a <c>22 10 01</c>.</summary>
    public byte[]? ServiceIntervals { get; set; }

    /// <summary>Serie F: respuesta completa a <c>22 F1 01</c>.</summary>
    public byte[]? Assembly { get; set; }

    public string? Vin { get; set; }

    /// <summary>Škoda: pieza, versión del programa y cómo se llama.</summary>
    public (string Part, string Software, string Name)? Labels { get; init; }

    /// <summary>Lo que valen algunos parámetros en este coche, por su nombre y en su unidad; el resto, lo de cualquiera.</summary>
    public IReadOnlyDictionary<string, double> Values { get; init; } = new Dictionary<string, double>();

    /// <summary>Variante con la que sintetizar detalles y datos en vivo (el perfil puede llegar después).</summary>
    public Func<VariantData?>? VariantSource { get; set; }

    public VariantData? Variant => VariantSource?.Invoke();

    /// <summary>Valores en bruto fijos por identificador (tienen prioridad).</summary>
    public ConcurrentDictionary<ushort, byte[]> LiveRaw { get; } = [];

    /// <summary>Permite fingir que los parámetros cambian con el tiempo.</summary>
    public Func<double> Clock { get; set; } = () => Environment.TickCount64 / 1000.0;

    /// <summary>Lo marca <see cref="SimulatedCar.EngineRunning"/>.</summary>
    internal volatile bool EngineRunning = true;

    /// <summary>Lo marca <see cref="SimulatedCar.ChargerConnected"/>.</summary>
    internal volatile bool ChargerConnected;

    /// <summary>Dice que ha borrado, pero no borra nada.</summary>
    public bool IgnoresClear { get; set; }

    public int ClearCount { get; private set; }

    /// <summary>La respuesta (solo datos) o null si no contesta.</summary>
    public byte[]? Respond(byte[] request) => Protocol switch
    {
        DiagnosticProtocol.Uds => RespondUds(request),
        DiagnosticProtocol.Obd => RespondObd(request),
        DiagnosticProtocol.Vag => RespondVag(request),
        _ => RespondKwp(request),
    };

    private byte[]? RespondKwp(byte[] request) => request switch
    {
        [0x1A, 0x80] => Identification,
        [0x18, 0x02, 0xFF, 0xFF] => List([0x58], Faults.Select(f => (f.Code, f.Status))),
        [0x22, 0x20, 0x00] => List([0x62, 0x20, 0x00], InfoMemory),
        [0x17, var high, var low] => Detail((ushort)((high << 8) | low)),
        [0x22, 0x10, 0x01] => ServiceIntervals ?? Negative(request, 0x31),
        [0x22, 0x10, 0x10] when Vin is not null => [0x62, 0x10, 0x10, .. System.Text.Encoding.ASCII.GetBytes(Vin)],
        // Un E90 grabado contesta esto a la pregunta con la que se identifica un serie F.
        [0x22, 0xF1, 0x50] => Negative(request, 0x12),
        [0x22, ..] => Negative(request, 0x31),
        [0x2C, 0x10, .. var ids] => Live(request, ids),
        [0x14, 0xFF, 0xFF] => Clear(),
        _ => Negative(request, 0x11),
    };

    private byte[]? RespondUds(byte[] request) => request switch
    {
        [0x22, 0xF1, 0x50] => Identification,
        [0x22, 0xF1, 0x90] when Vin is not null => [0x62, 0xF1, 0x90, .. System.Text.Encoding.ASCII.GetBytes(Vin)],
        [0x22, 0xF1, 0x01] when Assembly is not null => Assembly,
        [0x22, 0x20, 0x00] => [0x62, 0x20, 0x00, .. InfoMemory.SelectMany(e => Entry(e.Code, e.Status))],
        [0x22, var high, var low] => Value((ushort)((high << 8) | low)) is { } raw
            ? [0x62, high, low, .. raw]
            : Negative(request, 0x31),
        [0x19, 0x02, 0x0C] => [0x59, 0x02, 0xFF, .. Faults.SelectMany(f => Entry(f.Code, f.Status))],
        [0x19, 0x04, _, _, _, 0xFF] => Fault(request) is { } fault
            ? [0x59, 0x04, .. Entry(fault.Code, fault.Status), .. DemoValues.Snapshot(Variant, fault)]
            : Negative(request, 0x31),
        [0x19, 0x06, _, _, _, 0xFF] => Fault(request) is { } fault
            ? [0x59, 0x06, .. Entry(fault.Code, fault.Status), 0x01, 0x00, 0x02, fault.Frequency, 0x03, fault.Counter]
            : Negative(request, 0x31),
        _ => Negative(request, 0x11),
    };

    private byte[]? RespondObd(byte[] request) => request switch
    {
        [0x01, .. var pids] => DemoObd.Values(pids, Clock(), EngineRunning, ChargerConnected, Values, Monitors) ?? Negative(request, 0x12),
        // De qué avería son los datos guardados: cero si no hay ninguno.
        [0x02, 0x02, 0x00] => [0x42, 0x02, 0x00, (byte)((Frozen?.Code ?? 0) >> 8), (byte)(Frozen?.Code ?? 0)],
        [0x02, var pid, 0x00] => Frozen is not null && DemoObd.FreezeFrame(pid) is { } saved
            ? [0x42, pid, 0x00, .. saved]
            : Negative(request, 0x12),
        [0x03] => Codes(0x43, FaultStatus.ObdConfirmed),
        [0x07] => Codes(0x47, FaultStatus.ObdPending),
        [0x0A] => Codes(0x4A, FaultStatus.ObdPermanent),
        [0x09, 0x02] when Vin is not null => [0x49, 0x02, 0x01, .. System.Text.Encoding.ASCII.GetBytes(Vin)],
        [0x09, 0x04] => [0x49, 0x04, 0x01, .. "DEMO1234567890AB"u8],
        [0x22, ..] => RespondVag(request),
        _ => Negative(request, 0x11),
    };

    /// <summary>El testigo encendido, si hay alguna avería confirmada, y cuántas son.</summary>
    private byte Monitors => (byte)Faults.Count(f => (f.Status & FaultStatus.ObdConfirmed) != 0) is > 0 and var count
        ? (byte)(0x80 | count)
        : (byte)0;

    /// <summary>Solo se guardan los datos del momento de una avería: la primera confirmada.</summary>
    private SimulatedFault? Frozen => Faults.Find(f => (f.Status & FaultStatus.ObdConfirmed) != 0);

    private byte[] Codes(byte service, byte bit)
    {
        var codes = Faults.Where(f => (f.Status & bit) != 0).ToList();
        return [service, (byte)codes.Count, .. codes.SelectMany(f => new[] { (byte)(f.Code >> 8), (byte)f.Code })];
    }

    private byte[] RespondVag(byte[] request) => request switch
    {
        [0x22, 0xF1, 0x87] when Labels is { } l => [0x62, 0xF1, 0x87, .. Text(l.Part, 11)],
        [0x22, 0xF1, 0x89] when Labels is { } l => [0x62, 0xF1, 0x89, .. Text(l.Software, 4)],
        [0x22, 0xF1, 0x97] when Labels is { } l => [0x62, 0xF1, 0x97, .. Text(l.Name, 13)],
        [0x22, ..] => Negative(request, 0x31),
        [0x19, 0x02, var mask] =>
            [0x59, 0x02, 0xFF, .. Faults.Where(f => (f.Status & mask) != 0).SelectMany(f => Entry(f.Code, f.Status))],
        [0x19, 0x06, _, _, _, 0xFF] => Fault(request) is not { } fault
            ? Negative(request, 0x31)
            :
            [
                0x59, 0x06, .. Entry(fault.Code, fault.Status), 0x01, 0x04, fault.Frequency, 0x00, fault.Counter,
                (byte)(fault.MileageKm >> 16), (byte)(fault.MileageKm >> 8), (byte)fault.MileageKm, 0x1A, 0x0B, 0x0C, 0x0A, 0x1E, 0x00,
            ],
        _ => Negative(request, 0x11),
    };

    private static byte[] Text(string text, int length) => System.Text.Encoding.ASCII.GetBytes(text.PadRight(length));

    private SimulatedFault? Fault(byte[] request) =>
        Faults.FirstOrDefault(f => f.Code == ((request[2] << 16) | (request[3] << 8) | request[4]));

    private static byte[] Entry(int code, byte status) => [(byte)(code >> 16), (byte)(code >> 8), (byte)code, status];

    private static byte[] Negative(byte[] request, byte code) => [0x7F, request[0], code];

    private static byte[] List(byte[] prefix, IEnumerable<(int Code, byte Status)> entries)
    {
        var list = entries.ToList();
        var answer = new List<byte>(prefix) { (byte)list.Count };
        foreach (var (code, status) in list)
        {
            answer.Add((byte)(code >> 8));
            answer.Add((byte)code);
            answer.Add(status);
        }

        return [.. answer];
    }

    private byte[] Detail(ushort code)
    {
        var fault = Faults.FirstOrDefault(f => f.Code == code);
        if (fault is null)
        {
            return [0x57, 0x00];
        }

        return fault.Detail ?? DemoValues.Detail(Variant, fault) ?? [0x57, 0x00];
    }

    private byte[] Live(byte[] request, byte[] idBytes)
    {
        if (idBytes.Length > 0)
        {
            if (idBytes.Length % 2 != 0 || idBytes.Length / 2 > KwpRequests.MaxLiveParameters)
            {
                return Negative(request, 0x13);
            }

            _liveDefinition = [];
            for (var i = 0; i < idBytes.Length; i += 2)
            {
                _liveDefinition.Add((ushort)((idBytes[i] << 8) | idBytes[i + 1]));
            }
        }

        if (_liveDefinition is null)
        {
            return Negative(request, 0x22);
        }

        var answer = new List<byte> { 0x6C, 0x10 };
        foreach (var id in _liveDefinition)
        {
            if (Value(id) is { } raw)
            {
                answer.AddRange(raw);
            }
            else
            {
                _liveDefinition = null;
                return Negative(request, 0x31);
            }
        }

        return [.. answer];
    }

    private byte[]? Value(ushort id) => LiveRaw.TryGetValue(id, out var raw)
        ? raw
        : DemoValues.Live(Variant, id, Clock(), EngineRunning, ChargerConnected, Values);

    private byte[] Clear()
    {
        ClearCount++;
        if (!IgnoresClear)
        {
            Faults.RemoveAll(f => !f.ReturnsAfterClear);
            InfoMemory.Clear();
            foreach (var fault in Faults)
            {
                // Vuelve como nueva: lo que tenía guardado se ha perdido.
                fault.Frequency = 1;
                fault.MileageKm = 187_648;
                fault.Detail = null;
            }
        }

        return [0x54, 0xFF, 0xFF];
    }
}
