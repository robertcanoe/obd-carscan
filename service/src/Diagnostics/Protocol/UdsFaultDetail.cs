using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// El detalle de una avería en la serie F: lo que guardó al producirse (<c>19 04</c>) y sus contadores (<c>19 06</c>). La forma de
/// las dos respuestas es la de ISO 14229; qué es cada dato y cuánto ocupa, de las tablas de BMW.
/// </summary>
public static class UdsFaultDetail
{
    private const ushort Mileage = 0x1700;
    private const ushort UrgencyId = 0x1731;

    /// <summary>
    /// Los datos que acompañan a toda avería, iguales en todas las variantes (tabla <c>DTCSNAPSHOTIDENTIFIER</c>), con los bytes que
    /// ocupan. El 1701 es la hora del reloj interno del coche, que no se puede pasar a fecha, y el 1702 un código propio de BMW.
    /// </summary>
    private static readonly Dictionary<ushort, int> Common = new()
    {
        [Mileage] = 3, [0x1701] = 4, [0x1702] = 3, [UrgencyId] = 1, [0x1750] = 1, [0x1751] = 3, [0x1768] = 4, [0x1769] = 4,
    };

    /// <param name="snapshot">Respuesta a <c>19 04</c>, o null si no la dio.</param>
    /// <param name="counters">Respuesta a <c>19 06</c>, o null si no la dio.</param>
    /// <exception cref="DecodeException">Ninguna de las dos, o alguna no cuadra.</exception>
    public static FaultDetail Decode(int code, byte[]? snapshot, byte[]? counters, VariantData variant)
    {
        if (snapshot is null && counters is null)
        {
            throw new DecodeException("La centralita no ha dado ningún detalle.");
        }

        var records = new List<FaultRecord>();
        int? urgency = null;
        FaultStatus? status = null;
        if (snapshot is not null)
        {
            status = Header(snapshot, 0x04, code);
            records = Records(snapshot.AsSpan(6), variant, ref urgency);
        }

        int? frequency = null;
        int? healing = null;
        if (counters is not null)
        {
            // Si el estado ha cambiado entre las dos respuestas vale el último.
            status = Header(counters, 0x06, code);
            (frequency, healing) = Counters(counters.AsSpan(6));
        }

        return new FaultDetail(code, status!.Value, null, null, frequency, healing, records) { Urgency = urgency };
    }

    /// <summary><c>59</c>, el tipo de detalle, el código y su estado.</summary>
    private static FaultStatus Header(ReadOnlySpan<byte> data, byte kind, int code)
    {
        if (data.Length < 6 || data[0] != 0x59 || data[1] != kind
            || ((data[2] << 16) | (data[3] << 8) | data[4]) != code)
        {
            throw new DecodeException("Respuesta no reconocida como detalle de esa avería.");
        }

        return new FaultStatus(data[5], DiagnosticProtocol.Uds);
    }

    /// <summary>Número de registro y su valor: 1 condiciones, 2 apariciones y 3 curación, de un byte cada uno.</summary>
    private static (int? Frequency, int? Healing) Counters(ReadOnlySpan<byte> rest)
    {
        if (rest.Length % 2 != 0)
        {
            throw new DecodeException("Los contadores de la avería no cuadran.");
        }

        int? frequency = null;
        int? healing = null;
        for (var i = 0; i < rest.Length; i += 2)
        {
            switch (rest[i])
            {
                case 0x01:
                    break;
                case 0x02:
                    frequency = rest[i + 1];
                    break;
                case 0x03:
                    healing = rest[i + 1];
                    break;
                default:
                    throw new DecodeException($"Contador {rest[i]:X2} desconocido.");
            }
        }

        return (frequency, healing);
    }

    /// <summary>Por cada vez que se guardó: su número, cuántos datos lleva y, de cada uno, su identificador y su valor.</summary>
    private static List<FaultRecord> Records(ReadOnlySpan<byte> rest, VariantData variant, ref int? urgency)
    {
        var records = new List<FaultRecord>();
        while (rest.Length > 0)
        {
            if (rest.Length < 2)
            {
                throw new DecodeException("El detalle se corta a mitad de un registro.");
            }

            var count = rest[1];
            rest = rest[2..];
            int? mileage = null;
            var values = new List<EnvironmentValue>();
            for (var i = 0; i < count; i++)
            {
                if (rest.Length < 2)
                {
                    throw new DecodeException("El detalle se corta a mitad de un registro.");
                }

                var id = (ushort)((rest[0] << 8) | rest[1]);
                var definition = variant.Environment.GetValueOrDefault(id);
                var size = Common.TryGetValue(id, out var common) ? common : definition?.Size ?? 0;
                if (size == 0)
                {
                    records.Add(new FaultRecord(mileage, values) { Incomplete = true });
                    return records;
                }

                if (rest.Length < 2 + size)
                {
                    throw new DecodeException($"El dato {id:X4} se corta a la mitad.");
                }

                var bytes = rest.Slice(2, size);
                rest = rest[(2 + size)..];
                switch (id)
                {
                    case Mileage:
                        // FFFFFF es «no disponible».
                        mileage = bytes is [0xFF, 0xFF, 0xFF] ? null : (bytes[0] << 16) | (bytes[1] << 8) | bytes[2];
                        break;
                    case UrgencyId:
                        urgency = bytes[0] is 1 or 2 or 4 ? bytes[0] : urgency;
                        break;
                    default:
                        if (definition is { IsNumeric: true } && !Common.ContainsKey(id))
                        {
                            values.Add(FaultDetail.Interpret(definition, bytes, variant));
                        }

                        break;
                }
            }

            records.Add(new FaultRecord(mileage, values));
        }

        return records;
    }
}
