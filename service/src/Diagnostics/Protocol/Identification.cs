namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>Respuesta a <c>1A 80</c> (anexo E). Posiciones contadas con <c>5A 80</c> incluido.</summary>
public sealed record Identification(
    string? PartNumber,
    byte HardwareVersion,
    byte CodingIndex,
    ushort VariantIndex,
    string? Family,
    DateOnly? ProductionDate,
    byte Supplier,
    IReadOnlyList<string> SoftwareVersions)
{
    public static Identification Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 19 || data[0] != 0x5A || data[1] != 0x80)
        {
            throw new DecodeException($"Identificación no reconocida ({data.Length} bytes).");
        }

        var software = new List<string>();
        for (var i = 19; i + 3 <= data.Length && software.Count < 3; i += 3)
        {
            software.Add($"{data[i]:X2}.{data[i + 1]:X2}.{data[i + 2]:X2}");
        }

        return new Identification(
            PartNumber: Bcd(data.Slice(4, 4))?.TrimStart('0'),
            HardwareVersion: data[8],
            CodingIndex: data[9],
            VariantIndex: (ushort)((data[10] << 8) | data[11]),
            Family: Letters(data.Slice(12, 2)),
            ProductionDate: Date(data.Slice(14, 4)),
            Supplier: data[18],
            SoftwareVersions: software);
    }

    private static string? Bcd(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            if ((b >> 4) > 9 || (b & 0x0F) > 9)
            {
                return null;
            }
        }

        return Convert.ToHexString(bytes);
    }

    private static string? Letters(ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            if (!char.IsAsciiLetterOrDigit((char)b))
            {
                return null;
            }
        }

        return System.Text.Encoding.ASCII.GetString(bytes);
    }

    private static DateOnly? Date(ReadOnlySpan<byte> bytes)
    {
        var text = Bcd(bytes);
        return text is not null && DateOnly.TryParseExact(text, "yyyyMMdd", out var date) ? date : null;
    }
}
