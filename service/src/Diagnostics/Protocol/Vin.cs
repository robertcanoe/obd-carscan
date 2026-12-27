namespace ObdCarScan.Diagnostics.Protocol;

public static class Vin
{
    /// <summary>Respuesta a <c>22 10 10</c> de la CAS: <c>62 10 10</c> y 17 caracteres.</summary>
    public static string Decode(ReadOnlySpan<byte> data) => Decode(data, 0x10, 0x10);

    /// <summary>Respuesta a <c>22 F1 90</c> de la ZGW: <c>62 F1 90</c> y 17 caracteres.</summary>
    public static string DecodeUds(ReadOnlySpan<byte> data) => Decode(data, 0xF1, 0x90);

    private static string Decode(ReadOnlySpan<byte> data, byte high, byte low)
    {
        if (data.Length != 20 || data[0] != 0x62 || data[1] != high || data[2] != low)
        {
            throw new DecodeException("Respuesta no reconocida como número de bastidor.");
        }

        foreach (var b in data[3..])
        {
            if (!char.IsAsciiLetterOrDigit((char)b))
            {
                throw new DecodeException("El número de bastidor contiene caracteres no válidos.");
            }
        }

        return System.Text.Encoding.ASCII.GetString(data[3..]);
    }

    /// <summary>Deja visibles solo los tres primeros y los cuatro últimos caracteres.</summary>
    public static string Mask(string vin) =>
        vin.Length <= 7 ? new string('•', vin.Length) : $"{vin[..3]}{new string('•', vin.Length - 7)}{vin[^4..]}";
}
