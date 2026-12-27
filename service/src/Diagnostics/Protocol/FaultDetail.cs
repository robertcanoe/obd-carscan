using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Un dato ambiental ya interpretado. <see cref="Text"/> se usa para valores enumerados.</summary>
public sealed record EnvironmentValue(
    ushort Id,
    string SourceName,
    string? Unit,
    long Raw,
    double? Value,
    string? Text);

/// <summary>Un bloque del detalle: kilometraje y, si la variante los envía, datos ambientales.</summary>
/// <param name="MileageKm">Null si la centralita no lo guarda (solo pasa en la serie F).</param>
public sealed record FaultRecord(int? MileageKm, IReadOnlyList<EnvironmentValue> Values)
{
    /// <summary>
    /// La centralita envió más datos de los que describen sus tablas. Los anteriores valen, porque cada uno lleva su identificador;
    /// de los que siguen no se sabe ni cuánto ocupan. Solo pasa en la serie F.
    /// </summary>
    public bool Incomplete { get; init; }
}

/// <param name="Extended">Byte de tipo ampliado (<c>F_ART_ERW</c>), sin interpretar. No es el síntoma.</param>
/// <param name="PCode">Bytes del código P, sin validar (no se muestran hasta T-210).</param>
/// <param name="Frequency">Cuántas veces ha aparecido.</param>
/// <param name="Counter">Contador de olvido de la serie E, o de curación (<c>HLZ</c>) de la F.</param>
public sealed record FaultDetail(
    int Code,
    FaultStatus Status,
    byte? Extended,
    ushort? PCode,
    int? Frequency,
    int? Counter,
    IReadOnlyList<FaultRecord> Records)
{
    /// <summary>
    /// Lo que pide BMW al conductor (<c>Fehlerklasse</c>): 1 mirarlo en la próxima visita al taller, 2 en la próxima parada y 4 de
    /// inmediato. Null si la centralita no lo dice. Solo en la serie F.
    /// </summary>
    public int? Urgency { get; init; }

    /// <summary>
    /// Respuesta a <c>17 xxxx</c>. Devuelve <c>null</c> si la centralita no tiene detalle (<c>57 00</c>).
    /// Si la longitud no cuadra exactamente con la estructura de la variante, lanza
    /// <see cref="DecodeException"/>.
    /// </summary>
    public static FaultDetail? Decode(ReadOnlySpan<byte> data, VariantData variant)
    {
        if (data.Length >= 2 && data[0] == 0x57 && data[1] == 0x00)
        {
            if (data.Length != 2)
            {
                throw new DecodeException("Detalle sin entradas pero con datos.");
            }

            return null;
        }

        if (data.Length < 5 || data[0] != 0x57 || data[1] != 0x01)
        {
            throw new DecodeException("Respuesta no reconocida como detalle de avería.");
        }

        var layout = variant.Layout
            ?? throw new DecodeException($"{variant.Sgbd} no describe la estructura del detalle.");
        if (layout.PCode7)
        {
            throw new DecodeException("Estructura con código P de 7 caracteres: sin validar.");
        }

        var code = (data[2] << 8) | data[3];
        var status = new FaultStatus(data[4]);
        var position = 5;

        byte? extended = null;
        ushort? pcode = null;
        int? frequency = null;
        int? counter = null;
        if (layout.Extended)
        {
            extended = Take(data, ref position, 1)[0];
        }

        if (layout.PCode)
        {
            var bytes = Take(data, ref position, 2);
            pcode = (ushort)((bytes[0] << 8) | bytes[1]);
        }

        if (layout.Frequency)
        {
            frequency = Take(data, ref position, 1)[0];
        }

        if (layout.Counter)
        {
            counter = Take(data, ref position, 1)[0];
        }

        var rest = data[position..];
        var records = layout.ExtendedEnvironment
            ? DecodeBlocks(rest, variant, code)
            : DecodeMileages(rest);

        return new FaultDetail(code, status, extended, pcode, frequency, counter, records);
    }

    private static ReadOnlySpan<byte> Take(ReadOnlySpan<byte> data, ref int position, int count)
    {
        if (position + count > data.Length)
        {
            throw new DecodeException("El detalle es más corto de lo que indica su estructura.");
        }

        var slice = data.Slice(position, count);
        position += count;
        return slice;
    }

    private static List<FaultRecord> DecodeMileages(ReadOnlySpan<byte> rest)
    {
        if (rest.Length % 2 != 0)
        {
            throw new DecodeException("Los kilometrajes del detalle no cuadran.");
        }

        var records = new List<FaultRecord>(rest.Length / 2);
        for (var i = 0; i < rest.Length; i += 2)
        {
            records.Add(new FaultRecord(Mileage(rest.Slice(i, 2)), []));
        }

        return records;
    }

    private static List<FaultRecord> DecodeBlocks(ReadOnlySpan<byte> rest, VariantData variant, int code)
    {
        var ids = variant.EnvironmentByCode.TryGetValue(code, out var list) ? list : variant.DefaultEnvironment
            ?? throw new DecodeException($"{variant.Sgbd} no describe los datos ambientales de {code:X4}.");

        var definitions = new EnvironmentDefinition[ids.Count];
        var blockLength = 2;
        for (var i = 0; i < ids.Count; i++)
        {
            if (!variant.Environment.TryGetValue(ids[i], out var definition) || definition.Size == 0)
            {
                throw new DecodeException($"Dato ambiental 0x{ids[i]:X4} desconocido.");
            }

            definitions[i] = definition;
            blockLength += definition.Size;
        }

        if (rest.Length == 0 || rest.Length % blockLength != 0)
        {
            throw new DecodeException(
                $"Los datos ambientales ocupan {rest.Length} bytes, que no son bloques de {blockLength}.");
        }

        var records = new List<FaultRecord>(rest.Length / blockLength);
        for (var start = 0; start < rest.Length; start += blockLength)
        {
            var block = rest.Slice(start, blockLength);
            var position = 2;
            var values = new List<EnvironmentValue>(definitions.Length);
            foreach (var definition in definitions)
            {
                var bytes = block.Slice(position, definition.Size);
                position += definition.Size;
                values.Add(Interpret(definition, bytes, variant));
            }

            records.Add(new FaultRecord(Mileage(block[..2]), values));
        }

        return records;
    }

    internal static EnvironmentValue Interpret(
        EnvironmentDefinition definition, ReadOnlySpan<byte> bytes, VariantData variant)
    {
        var raw = RawValue.Read(bytes, definition.Signed, definition.LittleEndian);
        if (definition.ListTable is { } table)
        {
            var key = definition.Mask is uint mask
                ? (raw & mask) >> System.Numerics.BitOperations.TrailingZeroCount(mask)
                : raw;
            var text = variant.Lists.TryGetValue(table, out var entries) && entries.TryGetValue(key, out var found)
                ? found
                : null;
            return new EnvironmentValue(definition.Id, definition.Name, definition.Unit, raw, key, text);
        }

        return new EnvironmentValue(definition.Id, definition.Name, definition.Unit, raw, definition.Scale(raw), null);
    }

    /// <summary>El kilometraje se guarda en pasos de 8 km.</summary>
    private static int Mileage(ReadOnlySpan<byte> bytes) => ((bytes[0] << 8) | bytes[1]) * 8;
}

internal static class RawValue
{
    public static long Read(ReadOnlySpan<byte> bytes, bool signed, bool littleEndian)
    {
        long value = 0;
        if (littleEndian)
        {
            for (var i = bytes.Length - 1; i >= 0; i--)
            {
                value = (value << 8) | bytes[i];
            }
        }
        else
        {
            foreach (var b in bytes)
            {
                value = (value << 8) | b;
            }
        }

        if (signed && bytes.Length > 0 && bytes.Length < 8)
        {
            var sign = 1L << ((bytes.Length * 8) - 1);
            if ((value & sign) != 0)
            {
                value -= 1L << (bytes.Length * 8);
            }
        }

        return value;
    }
}
