using System.Collections.Concurrent;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.CableSimulator;

/// <summary>Una avería de una centralita simulada.</summary>
public sealed class SimulatedFault(ushort code, byte status)
{
    public ushort Code { get; } = code;

    public byte Status { get; set; } = status;

    /// <summary>Respuesta completa a <c>17 xxxx</c>; si falta, se sintetiza con el perfil.</summary>
    public byte[]? Detail { get; set; }

    /// <summary>Sigue presente: vuelve a aparecer después de borrar.</summary>
    public bool ReturnsAfterClear { get; set; }

    public int MileageKm { get; set; } = 182_000;

    /// <summary>Cuántas veces ha aparecido.</summary>
    public byte Frequency { get; set; } = 3;
}

/// <summary>
/// Una centralita simulada que contesta a las peticiones del anexo E y al borrado (<c>14 FF FF</c>).
/// Cualquier otra cosa la rechaza, como haría una real con un servicio que no admite.
/// </summary>
public sealed class SimulatedEcu(byte address, byte[]? identification)
{
    private List<ushort>? _liveDefinition;

    public byte Address { get; } = address;

    public byte[]? Identification { get; set; } = identification;

    public List<SimulatedFault> Faults { get; } = [];

    public List<(ushort Code, byte Status)> InfoMemory { get; } = [];

    /// <summary>Respuesta completa a <c>22 10 01</c>.</summary>
    public byte[]? ServiceIntervals { get; set; }

    public string? Vin { get; set; }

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
    public byte[]? Respond(byte[] request) => request switch
    {
        [0x1A, 0x80] => Identification,
        [0x18, 0x02, 0xFF, 0xFF] => List([0x58], Faults.Select(f => (f.Code, f.Status))),
        [0x22, 0x20, 0x00] => List([0x62, 0x20, 0x00], InfoMemory),
        [0x17, var high, var low] => Detail((ushort)((high << 8) | low)),
        [0x22, 0x10, 0x01] => ServiceIntervals ?? Negative(request, 0x31),
        [0x22, 0x10, 0x10] when Vin is not null => [0x62, 0x10, 0x10, .. System.Text.Encoding.ASCII.GetBytes(Vin)],
        [0x22, ..] => Negative(request, 0x31),
        [0x2C, 0x10, .. var ids] => Live(request, ids),
        [0x14, 0xFF, 0xFF] => Clear(),
        _ => Negative(request, 0x11),
    };

    private static byte[] Negative(byte[] request, byte code) => [0x7F, request[0], code];

    private static byte[] List(byte[] prefix, IEnumerable<(ushort Code, byte Status)> entries)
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
            if (LiveRaw.TryGetValue(id, out var raw))
            {
                answer.AddRange(raw);
            }
            else if (DemoValues.Live(Variant, id, Clock(), EngineRunning, ChargerConnected) is { } synthesized)
            {
                answer.AddRange(synthesized);
            }
            else
            {
                _liveDefinition = null;
                return Negative(request, 0x31);
            }
        }

        return [.. answer];
    }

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
