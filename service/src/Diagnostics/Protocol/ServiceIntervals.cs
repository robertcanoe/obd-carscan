namespace ObdCarScan.Diagnostics.Protocol;

public enum IntervalUnit
{
    Unknown = 0,
    Distance = 1,
    Time = 2,
}

/// <summary>Entrada de 12 bytes de la respuesta a <c>22 10 01</c> (anexo E).</summary>
/// <param name="Remaining">Kilómetros si <see cref="Unit"/> es distancia; días si es tiempo.</param>
public sealed record ServiceInterval(
    byte Kind,
    int Remaining,
    IntervalUnit Unit,
    int ResetCount,
    int PercentAvailable,
    int TotalThousandKm,
    int? DueMonth,
    int? DueYear,
    string RawHex)
{
    public const int EntryLength = 12;

    public static IReadOnlyList<ServiceInterval> Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 3 || data[0] != 0x62 || data[1] != 0x10 || data[2] != 0x01)
        {
            throw new DecodeException("Respuesta no reconocida como intervalos de servicio.");
        }

        var body = data[3..];
        if (body.Length % EntryLength != 0)
        {
            throw new DecodeException(
                $"Los intervalos ocupan {body.Length} bytes, que no es un múltiplo de {EntryLength}.");
        }

        var intervals = new List<ServiceInterval>(body.Length / EntryLength);
        for (var offset = 0; offset < body.Length; offset += EntryLength)
        {
            var e = body.Slice(offset, EntryLength);
            var unit = e[3] switch
            {
                1 => IntervalUnit.Distance,
                2 => IntervalUnit.Time,
                _ => IntervalUnit.Unknown,
            };
            // Con signo: un intervalo vencido se indica con un valor negativo.
            var raw = (short)((e[1] << 8) | e[2]);
            var month = e[7] is >= 1 and <= 12 ? e[7] : (int?)null;
            intervals.Add(new ServiceInterval(
                Kind: e[0],
                Remaining: unit == IntervalUnit.Distance ? raw * 10 : raw,
                Unit: unit,
                ResetCount: e[4],
                PercentAvailable: e[5],
                TotalThousandKm: e[6],
                DueMonth: month,
                DueYear: month is null ? null : 2000 + e[8],
                RawHex: Convert.ToHexString(e)));
        }

        return intervals;
    }
}
