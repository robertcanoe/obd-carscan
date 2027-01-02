namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Quién es una centralita. En la serie E lo dice todo una respuesta (<c>1A 80</c>); en la F solo se pregunta su índice de variante
/// (<c>22 F1 50</c>), que basta para reconocerla. En un coche con adaptador OBD, su pieza, su programa y cómo se llama ella misma. Lo
/// que no se sabe queda en null.
/// </summary>
public sealed record Identification(
    string? PartNumber,
    byte? HardwareVersion,
    byte? CodingIndex,
    int VariantIndex,
    string? Family,
    DateOnly? ProductionDate,
    byte? Supplier,
    IReadOnlyList<string> SoftwareVersions)
{
    /// <summary>Cómo se llama a sí misma, por ejemplo «R4 1.2l TFS». Solo en el Škoda.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Solo del motor y en OBD-II: qué valores en vivo tiene, según él, en hexadecimal y seguidos. Son los únicos que se le piden.
    /// </summary>
    public string? Values { get; init; }

    /// <summary>Una centralita de un coche con adaptador OBD. No tienen un índice que diga su variante.</summary>
    public static Identification Obd(string? partNumber, IReadOnlyList<string> software) =>
        new(partNumber, null, null, 0, null, null, null, software);

    /// <summary>Respuesta a <c>22 F1 50</c>: <c>62 F1 50</c> y tres bytes.</summary>
    public static Identification DecodeUds(ReadOnlySpan<byte> data)
    {
        if (data.Length != 6 || data[0] != 0x62 || data[1] != 0xF1 || data[2] != 0x50)
        {
            throw new DecodeException($"Identificación no reconocida ({data.Length} bytes).");
        }

        return new Identification(null, null, null, (data[3] << 16) | (data[4] << 8) | data[5], null, null, null, []);
    }

    /// <summary>Respuesta a <c>1A 80</c> (anexo E). Posiciones contadas con <c>5A 80</c> incluido.</summary>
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
            VariantIndex: (data[10] << 8) | data[11],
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
