namespace ObdCarScan.Diagnostics.Vehicle;

/// <summary>Un valor leído de la DDE y guardado con el escaneo, en las unidades de la base de datos.</summary>
public sealed record VehicleReading(string Name, double Value, string? Unit);

/// <summary>Lo que dijo la DDE del filtro de partículas en un escaneo.</summary>
/// <param name="Problem">Por qué no hay valores, si no se pudieron leer.</param>
public sealed record FilterReading(string Sgbd, IReadOnlyList<VehicleReading> Values, string? Problem = null)
{
    /// <summary>
    /// Los parámetros del filtro (anexo A y la tabla de medidas de la DDE). Cada variante tiene un
    /// subconjunto: se piden los que declara.
    /// </summary>
    public static readonly IReadOnlyList<string> Parameters =
    [
        "IMRUP", "IMPAS", "IDSLRE", "PFltRgn_tiSnceRgn", "PFltRgn_ctRgnSucEEP_mp", "IKMZWREG",
        "IKMRE0", "IKMRE1", "IKMRE2", "IKMRE3", "IKMRE4", "PCBS_lDistanceOut", "PCBS_lSumDPFChng",
        "PFltRgn_numRgn", "ISRBF", "CoEOM_stOpModeAct",
    ];
}
