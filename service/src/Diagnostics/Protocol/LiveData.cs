using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Diagnostics.Protocol;

public sealed record LiveValue(ParameterDefinition Parameter, long Raw, double Value);

public static class LiveData
{
    /// <summary>Respuesta a <c>2C 10</c>: <c>6C 10</c> y los valores en el orden pedido.</summary>
    public static IReadOnlyList<LiveValue> Decode(
        ReadOnlySpan<byte> data, IReadOnlyList<ParameterDefinition> requested)
    {
        if (data.Length < 2 || data[0] != 0x6C || data[1] != 0x10)
        {
            throw new DecodeException("Respuesta no reconocida como datos en vivo.");
        }

        var expected = 2;
        foreach (var parameter in requested)
        {
            if (parameter.Size == 0)
            {
                throw new DecodeException($"{parameter.Name}: tipo de dato desconocido ({parameter.DataType}).");
            }

            expected += parameter.Size;
        }

        if (data.Length != expected)
        {
            throw new DecodeException($"Se esperaban {expected} bytes de datos en vivo y llegaron {data.Length}.");
        }

        var position = 2;
        var values = new List<LiveValue>(requested.Count);
        foreach (var parameter in requested)
        {
            var bytes = data.Slice(position, parameter.Size);
            position += parameter.Size;
            var raw = RawValue.Read(bytes, parameter.Signed, parameter.LittleEndian);
            values.Add(new LiveValue(parameter, raw, parameter.Scale(raw)));
        }

        return values;
    }
}
