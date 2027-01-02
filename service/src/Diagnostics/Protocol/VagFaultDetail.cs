using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// Lo que guarda de una avería una centralita del grupo Volkswagen (<c>19 06</c>). El reparto de los bytes no es público: es el que
/// dedujo el autor de dtcsweep comparando los de un Golf con lo que enseñaba VCDS. Solo se interpreta si la respuesta tiene esa forma
/// exacta y lo que sale es posible; si no, se guarda en bruto.
/// </summary>
public static class VagFaultDetail
{
    /// <summary>Lo que se le dice al usuario: es una deducción de otro coche.</summary>
    public const string Caution =
        "Las veces y los kilómetros se interpretan como en otro coche del grupo: sin contrastar en este.";

    public const string UnknownShape = "La centralita guarda más datos de esta avería en un formato que no se conoce.";

    private const int Length = 20;
    private const int HighestMileage = 999_999;

    /// <returns>Null si contesta, pero no con esa forma.</returns>
    /// <exception cref="DecodeException">No es el detalle de esa avería.</exception>
    public static FaultDetail? Decode(int code, ReadOnlySpan<byte> data)
    {
        if (data.Length < 6 || data[0] != 0x59 || data[1] != 0x06 || ((data[2] << 16) | (data[3] << 8) | data[4]) != code)
        {
            throw new DecodeException("Respuesta no reconocida como detalle de esa avería.");
        }

        if (data.Length != Length || data[6] != 0x01)
        {
            return null;
        }

        var frequency = data[8];
        var mileage = (data[11] << 16) | (data[12] << 8) | data[13];
        return frequency == 0 || mileage is 0 or > HighestMileage
            ? null
            : new FaultDetail(code, new FaultStatus(data[5], DiagnosticProtocol.Vag), null, null, frequency, data[10],
                [new FaultRecord(mileage, [])]);
    }
}
