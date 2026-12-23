using System.Globalization;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Reports;

/// <summary>Las averías de un escaneo en CSV, para llevarlas a una hoja de cálculo. No lleva el bastidor.</summary>
public static class ScanCsv
{
    public static string Write(ScanView scan, DataOrigin origin)
    {
        var csv = Csv.Begin(origin);
        csv.Append("# Escaneo: ")
            .Append(scan.StartedAt.ToLocalTime().ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture)).Append('\n');
        if (scan.Note is not null)
        {
            csv.Append("# Nota: ").Append(Csv.Line(scan.Note)).Append('\n');
        }

        // Lo que no se leyó no aparece entre las averías, y no es que esté bien.
        var unread = scan.Modules.Where(m => m.Status != ResultStatus.NotInstalled && m.Faults is null).Select(m => m.ShortName).ToList();
        if (unread.Count > 0 || !scan.Complete)
        {
            csv.Append("# Incompleto. Sin leer: ").Append(unread.Count == 0 ? "no se sabe" : string.Join(", ", unread)).Append('\n');
        }

        Csv.Row(csv, "origen", "centralita", "direccion", "variante", "codigo", "averia", "estado", "gravedad", "codigo_p", "apariciones",
            "primer_km", "ultimo_km", "original");
        foreach (var module in scan.Modules)
        {
            foreach (var fault in module.Faults ?? [])
            {
                Csv.Row(csv, Csv.Source(origin), module.ShortName, module.Address.ToString("X2", CultureInfo.InvariantCulture), module.Sgbd,
                    fault.CodeHex, fault.Title, HtmlReport.Presence(fault.Status), HtmlReport.Name(fault.Severity.Level), fault.PCode?.Code,
                    fault.Frequency?.ToString(CultureInfo.InvariantCulture), Km(fault.Records.Count > 0 ? fault.Records[0].MileageKm : null),
                    Km(fault.Records.Count > 0 ? fault.Records[^1].MileageKm : null), fault.Original);
            }
        }

        return csv.ToString();
    }

    private static string? Km(int? value) => value?.ToString(CultureInfo.InvariantCulture);
}
