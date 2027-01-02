namespace ObdCarScan.Service.Ports;

/// <summary>
/// Qué dice ser el chip USB de un cable y qué se puede pensar de ello. El identificador lo pone el fabricante y las copias
/// llevan el mismo: nada de esto demuestra que un chip sea auténtico.
/// </summary>
public static class UsbChip
{
    public const string AdvertisedId = "0403:6001";

    /// <summary>La revisión con la que se identifica un FT232R (<c>bcdDevice</c>), la misma que usa el controlador de Linux.</summary>
    public const string AdvertisedRevision = "6.00";

    /// <summary>
    /// Números de serie que se repiten en muchas copias. Los señalan varias guías independientes, no FTDI: es un indicio
    /// fuerte, no una prueba.
    /// </summary>
    private static readonly HashSet<string> CopiedSerials = new(StringComparer.OrdinalIgnoreCase) { "A50285BI", "00000000" };

    private const string NotProof =
        "Las copias se identifican igual, así que esto no demuestra que sea auténtico. Lo que cuenta es que la " +
        "«Comprobación del cable» salga bien en el coche.";

    /// <param name="product">Cómo se presenta en el USB: «ScanTool.net LLC OBDLink EX».</param>
    public static (string Name, IReadOnlyList<PortAdvice> Advice) Describe(
        string? usbId, string? revision, string? serial, string? product = null)
    {
        if (IsObdLink(product))
        {
            return ("OBDLink", [new PortAdvice("info",
                "Se identifica como un adaptador OBDLink: con él se lee el Škoda. Los BMW necesitan el cable K+DCAN.")]);
        }

        switch (usbId?.ToLowerInvariant())
        {
            case AdvertisedId when revision is AdvertisedRevision or null:
                return ("FT232R", FtdiAdvice(serial));
            case AdvertisedId:
                var model = FtdiModel(revision);
                return (model, [new PortAdvice("warning",
                    $"Se identifica como {model} (revisión {revision}), no como el FT232R de los cables K+DCAN (revisión " +
                    $"{AdvertisedRevision}). Puede funcionar, pero no es el chip anunciado.")]);
            case "0403:0000":
                return ("FTDI anulado", [new PortAdvice("warning",
                    "Es una copia que un controlador de FTDI para Windows ya ha marcado: le cambió el identificador a 0000. En " +
                    "Linux puede llegar a funcionar, pero no es de fiar. Si puedes, devuelve el cable.")]);
            case { } id when id.StartsWith("0403:", StringComparison.Ordinal):
                return (FtdiModel(revision), [new PortAdvice("info", "Chip de FTDI, pero no el FT232R habitual en los cables K+DCAN.")]);
            case "1a86:7523" or "1a86:5523":
                return ("CH340", [new PortAdvice("warning",
                    "Chip CH340: no es el FT232R que piden los cables K+DCAN, y su latencia no se puede ajustar. Si lo compraste " +
                    "como FTDI, no es lo anunciado.")]);
            case "10c4:ea60":
                return ("CP210x", [new PortAdvice("warning", "Chip CP210x: no es el de los cables K+DCAN recomendados.")]);
            case "067b:2303" or "067b:23a3":
                return ("PL2303", [new PortAdvice("warning", "Chip PL2303: no es el de los cables K+DCAN recomendados.")]);
            default:
                return ("Desconocido", [new PortAdvice("info",
                    "Chip no reconocido. La «Comprobación del cable», en el coche, dirá si es un cable K+DCAN.")]);
        }
    }

    /// <summary>Un ELM327 no dice lo que es: con cualquier otro nombre no se sabe.</summary>
    public static bool IsObdLink(string? product) => product?.Contains("OBDLink", StringComparison.OrdinalIgnoreCase) == true;

    private static List<PortAdvice> FtdiAdvice(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return
            [
                new PortAdvice("warning",
                    "Se identifica como FT232R, pero no lleva número de serie, y los FT232R salen de fábrica con uno propio. " +
                    NotProof),
            ];
        }

        return CopiedSerials.Contains(serial)
            ?
            [
                new PortAdvice("warning",
                    $"Se identifica como FT232R, pero su número de serie ({serial}) se repite en muchas copias: casi seguro que " +
                    "no es auténtico. Los chips copiados pueden perder datos. Si puedes, devuelve el cable."),
            ]
            : [new PortAdvice("info", "Se identifica como FT232R, el chip de los cables K+DCAN recomendados. " + NotProof)];
    }

    /// <summary>El modelo según la revisión, con los mismos valores que el controlador <c>ftdi_sio</c> de Linux.</summary>
    private static string FtdiModel(string? revision) => revision switch
    {
        "2.00" => "FT232A",
        "4.00" => "FT232B",
        "5.00" => "FT2232C",
        "6.00" => "FT232R",
        "7.00" => "FT2232H",
        "8.00" => "FT4232H",
        "9.00" => "FT232H",
        "10.00" => "FT-X",
        _ => "FTDI",
    };
}
