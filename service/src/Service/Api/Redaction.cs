using System.Text;

namespace ObdCarScan.Service.Api;

/// <summary>Quita bastidor y posibles números de serie de lo que se exporta (sección 6.7).</summary>
public static class Redaction
{
    /// <summary>
    /// Hasta donde llega la identificación documentada (versiones de software). Lo que venga después
    /// podría ser un número de serie y no se exporta.
    /// </summary>
    private const int DocumentedIdentification = 28;

    public static string? Response(string requestHex, string? responseHex, IReadOnlyCollection<string> vins)
    {
        if (responseHex is null)
        {
            return null;
        }

        var data = Convert.FromHexString(responseHex);
        var truncated = false;
        if (requestHex.StartsWith("1A80", StringComparison.OrdinalIgnoreCase) && data.Length > DocumentedIdentification)
        {
            data = data[..DocumentedIdentification];
            truncated = true;
        }

        // El bastidor, como se pide en cada generación.
        if ((requestHex.StartsWith("221010", StringComparison.OrdinalIgnoreCase)
            || requestHex.StartsWith("22F190", StringComparison.OrdinalIgnoreCase)) && data.Length > 3)
        {
            data.AsSpan(3).Fill((byte)'X');
        }

        foreach (var vin in vins.Where(v => v.Length >= 7))
        {
            // Las 7 últimas posiciones son el número de serie: tampoco salen sueltas.
            Mask(data, Encoding.ASCII.GetBytes(vin));
            Mask(data, Encoding.ASCII.GetBytes(vin[^7..]));
        }

        return Convert.ToHexString(data) + (truncated ? "…" : "");
    }

    private static void Mask(byte[] data, byte[] secret)
    {
        var at = data.AsSpan().IndexOf(secret);
        while (at >= 0)
        {
            data.AsSpan(at, secret.Length).Fill((byte)'X');
            var next = data.AsSpan(at + secret.Length).IndexOf(secret);
            at = next < 0 ? -1 : at + secret.Length + next;
        }
    }
}
