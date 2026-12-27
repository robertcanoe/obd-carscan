using ObdCarScan.Service.Api;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Reports;

/// <summary>Qué ha cambiado entre dos escaneos: para enseñar cómo estaba el coche antes y después de una reparación.</summary>
public static class ComparisonReport
{
    public static string Write(ScanView before, ScanView after, DiffView diff, DateTimeOffset generatedAt, DataOrigin origin)
    {
        var page = new ReportPage(
            $"Comparación de diagnósticos {after.Car.Chassis}", $"Comparación de diagnósticos · {after.Car.Name}", origin);
        page.Paragraph($"Informe del {ReportPage.Date(generatedAt)} · OBD CarScan {AppInfo.Version}", "muted");
        page.Table(["", "Fecha", "Kilometraje", "Batería", "Alcance", "Nota"], [Header("Antes", before), Header("Después", after)]);
        if (diff.Problem is not null)
        {
            page.Paragraph(diff.Problem);
            return page.Finish();
        }

        page.Paragraph(
            $"{Count(diff, m => m.New)} nuevas, {Count(diff, m => m.Gone)} que ya no están y {Count(diff, m => m.Persistent)} que siguen.");
        if (diff.Modules.Any(m => !m.Comparable))
        {
            page.Paragraph("Alguna centralita no se pudo leer en los dos escaneos: de esas no se puede concluir nada.");
        }

        foreach (var module in diff.Modules)
        {
            page.Heading(module.ShortName);
            if (!module.Comparable)
            {
                page.Paragraph($"No comparable: {module.Reason}");
            }
            else if (module.New.Count + module.Gone.Count + module.Persistent.Count == 0)
            {
                page.Paragraph("Sin averías en los dos escaneos.");
            }
            else
            {
                page.Table(["Cambio", "Código", "Avería", "Antes", "Después"],
                [
                    .. module.New.Select(f => Row("Nueva", f)),
                    .. module.Gone.Select(f => Row("Ya no está", f)),
                    .. module.Persistent.Select(f => Row("Sigue", f)),
                ]);
            }
        }

        page.Html.Append("<footer>");
        page.Paragraph(
            "Que una avería ya no esté puede ser porque se arregló o porque se borró. Traducciones propias automáticas, sin revisión " +
            "humana. No se incluye el bastidor.");
        page.Html.Append("</footer>");
        return page.Finish();
    }

    private static int Count(DiffView diff, Func<ModuleDiffView, IReadOnlyList<DiffFaultView>> which) => diff.Modules.Sum(m => which(m).Count);

    private static IReadOnlyList<string?> Header(string name, ScanView scan) =>
    [
        name, ReportPage.Date(scan.StartedAt),
        scan.OdometerKm is { } km ? $"{km.ToString("N0", ReportPage.Spanish)} km" : null,
        scan.Voltage is { } volts ? $"{volts.ToString("0.0", ReportPage.Spanish)} V" : null,
        (scan.Scope is null ? "completo" : "módulos sueltos") + (scan.Complete ? "" : ", incompleto"), scan.Note,
    ];

    private static IReadOnlyList<string?> Row(string change, DiffFaultView fault) =>
    [
        change, fault.CodeHex, fault.Title ?? "Código sin texto",
        fault.Before is null ? null : HtmlReport.Presence(fault.Before), fault.After is null ? null : HtmlReport.Presence(fault.After),
    ];
}
