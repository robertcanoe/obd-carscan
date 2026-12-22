using System.Globalization;
using System.Net;
using System.Text;
using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Reports;

/// <summary>
/// Informe de un escaneo en HTML autocontenido (T-209), para guardar o imprimir a PDF desde el navegador.
/// No incluye el bastidor salvo que se pida, ni números de serie.
/// </summary>
public static class HtmlReport
{
    private static readonly CultureInfo Spanish = SpanishCulture.Value;

    private const string Style = """
        body{font:14px/1.45 system-ui,sans-serif;margin:24px;color:#161616;max-width:900px}
        h1{font-size:22px;margin:0 0 4px}h2{font-size:17px;margin:24px 0 6px;border-bottom:2px solid #c77700}
        table{border-collapse:collapse;width:100%;margin:6px 0}
        th,td{border:1px solid #ccc;padding:4px 8px;text-align:left;vertical-align:top}
        th{background:#f3f3f3}.muted{color:#666}.original{color:#555;font-style:italic}
        .simulated{border:3px solid #b00020;color:#b00020;font-weight:bold;font-size:16px;padding:10px;margin:0 0 14px}
        .fault{break-inside:avoid;margin:10px 0}footer{margin-top:28px;font-size:12px;color:#555}
        @media print{body{margin:0}}
        """;

    /// <param name="origin">Un informe del simulador lo dice en el título, arriba y abajo: no se puede confundir.</param>
    public static string Write(ScanView scan, string? vin, DateTimeOffset generatedAt, DataOrigin origin)
    {
        var simulated = origin == DataOrigin.Simulated;
        var html = new StringBuilder();
        html.Append("<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><title>")
            .Append(simulated ? "SIMULADO · " : "").Append("Informe de diagnóstico E90</title><style>").Append(Style)
            .Append("</style></head><body>");
        if (simulated)
        {
            Simulated(html);
        }

        html.Append("<h1>").Append(simulated ? "SIMULADO · " : "").Append("Informe de diagnóstico · BMW E90</h1>");
        html.Append("<p class=\"muted\">Escaneo del ").Append(Date(scan.StartedAt)).Append(" · informe del ")
            .Append(Date(generatedAt)).Append(" · OBD CarScan ").Append(Encode(AppInfo.Version)).Append("</p>");
        html.Append("<table><tr><th>Kilometraje</th><td>")
            .Append(scan.OdometerKm is { } km ? $"{km.ToString("N0", Spanish)} km" : "no disponible")
            .Append("</td></tr>");
        if (vin is not null)
        {
            html.Append("<tr><th>Bastidor</th><td>").Append(Encode(vin)).Append("</td></tr>");
        }

        if (scan.Voltage is { } volts)
        {
            html.Append("<tr><th>Batería</th><td>").Append(volts.ToString("0.0", Spanish)).Append(" V")
                .Append(volts < DiagnosisSession.LowVoltage
                    ? " · <b>baja</b>: con poca tensión las centralitas pueden apuntar averías que no son reales"
                    : "")
                .Append("</td></tr>");
        }

        html.Append("<tr><th>Alcance</th><td>")
            .Append(scan.Scope is null ? "Escaneo completo" : "Reintento de módulos sueltos")
            .Append(scan.Complete ? "" : " (incompleto)").Append("</td></tr>");
        if (scan.Problem is not null)
        {
            html.Append("<tr><th>Aviso</th><td>").Append(Encode(scan.Problem)).Append("</td></tr>");
        }

        html.Append("</table>");
        Summary(html, scan);
        foreach (var module in Installed(scan))
        {
            Module(html, module);
        }

        if (scan.Modules.Where(m => m.Status == ResultStatus.NotInstalled).Select(m => m.ShortName).ToList()
            is { Count: > 0 } absent)
        {
            html.Append("<p class=\"muted\">No contestan, y puede que este coche no los lleve: ")
                .Append(Encode(string.Join(", ", absent))).Append(".</p>");
        }

        html.Append("<footer><p>Gravedad (orientativa): ");
        html.AppendJoin(" ", SeverityRule.Explanation.Select(l => $"<b>{Name(l.Level)}</b>: {Encode(l.Description)}"));
        html.Append("</p><p>Traducciones propias automáticas, sin revisión humana; el texto original de BMW " +
            "aparece debajo. Lecturas pendientes de contrastar con el coche y con una herramienta " +
            "independiente.</p></footer>");
        if (simulated)
        {
            Simulated(html);
        }

        return html.Append("</body></html>").ToString();
    }

    private static void Simulated(StringBuilder html) =>
        html.Append("<p class=\"simulated\">").Append(Encode(DataOrigins.Notice)).Append("</p>");

    private static List<ModuleView> Installed(ScanView scan) =>
        scan.Modules.Where(m => m.Status != ResultStatus.NotInstalled).ToList();

    private static void Summary(StringBuilder html, ScanView scan)
    {
        var modules = Installed(scan);
        var read = modules.Count(m => m.Status == ResultStatus.Ok && m.Faults is not null);
        var missing = modules.Count - read;
        var faults = modules.SelectMany(m => m.Faults ?? []).ToList();
        html.Append("<p>").Append(read).Append(" módulos leídos, ").Append(missing)
            .Append(" sin leer. ").Append(faults.Count).Append(" averías guardadas, ")
            .Append(faults.Count(f => f.Status.Present)).Append(" presentes ahora.</p>");
    }

    private static void Module(StringBuilder html, ModuleView module)
    {
        html.Append("<h2>").Append(Encode(module.ShortName)).Append(" · ").Append(Encode(module.Name)).Append("</h2>");
        var identification = new List<string>();
        if (module.Identification?.PartNumber is { } part)
        {
            identification.Add($"Pieza {part}");
        }

        if (module.Identification?.ProductionDate is { } date)
        {
            identification.Add($"fabricada el {date.ToString("d 'de' MMMM 'de' yyyy", Spanish)}");
        }

        identification.Add(module.Sgbd is { } sgbd ? $"variante {sgbd}" : "no identificado");
        html.Append("<p class=\"muted\">").Append(Encode(string.Join(" · ", identification))).Append("</p>");

        if (module.Status == ResultStatus.NoResponse)
        {
            html.Append("<p>No ha contestado.</p>");
            return;
        }

        if (module.Faults is null)
        {
            html.Append("<p>Sus averías no se pudieron leer: ")
                .Append(Encode(module.FaultsProblem ?? module.Problem ?? "sin detalle")).Append("</p>");
            return;
        }

        if (module.Faults.Count == 0)
        {
            html.Append("<p>Sin averías.</p>");
            return;
        }

        foreach (var fault in module.Faults.OrderByDescending(f => f.Severity.Level).ThenBy(f => f.Code))
        {
            Fault(html, fault);
        }
    }

    private static void Fault(StringBuilder html, FaultView fault)
    {
        html.Append("<div class=\"fault\"><table><tr><th style=\"width:110px\">").Append(fault.CodeHex)
            .Append("</th><td><b>").Append(Encode(fault.Title)).Append("</b>");
        if (fault.Translation is not null && fault.Original is not null)
        {
            var original = fault.Symptom is { Specific: true } specific
                ? $"{fault.Original}: {specific.Original}"
                : fault.Original;
            html.Append("<br><span class=\"original\">").Append(Encode(original)).Append("</span>");
        }

        html.Append("</td></tr><tr><th>Estado</th><td>").Append(Presence(fault.Status))
            .Append(fault.Status.WarningLamp ? " · puede encender un testigo" : "").Append(" · gravedad ")
            .Append(Name(fault.Severity.Level).ToLowerInvariant()).Append("</td></tr>");
        if (fault.Symptom is { Specific: false } symptom)
        {
            Row(html, "Síntoma", symptom.Text);
        }

        if (fault.PossibleCauses.Count > 0)
        {
            Row(html, "Causas que BMW asocia", string.Join("; ", fault.PossibleCauses.Select(c => c.Text)));
        }

        if (fault.Extended.Count > 0)
        {
            Row(html, "Tipo ampliado", string.Join("; ", fault.Extended.Select(e => e.Text)));
        }

        if (fault.PCode is { } pcode)
        {
            html.Append("<tr><th>Código P</th><td>").Append(Encode(pcode.Code)).Append(' ')
                .Append(Encode(pcode.Text ?? "")).Append("</td></tr>");
        }

        html.Append("<tr><th>Apariciones</th><td>")
            .Append(fault.Frequency?.ToString(Spanish) ?? "no disponible").Append("</td></tr>");
        if (fault.Records.Count == 0)
        {
            html.Append("<tr><th>Detalle</th><td>no disponible</td></tr>");
        }
        else
        {
            html.Append("<tr><th>Kilometraje</th><td>")
                .Append(Encode(string.Join(", ", fault.Records.Select(r => $"{r.MileageKm.ToString("N0", Spanish)} km"))))
                .Append("</td></tr>");
            var last = fault.Records[^1];
            if (last.Values.Count > 0)
            {
                html.Append("<tr><th>Datos (último registro)</th><td>")
                    .AppendJoin("<br>", last.Values.Select(v => $"{Encode(v.Name)}: {Encode(Value(v))}"))
                    .Append("</td></tr>");
            }
        }

        html.Append("</table></div>");
    }

    private static void Row(StringBuilder html, string name, string text) =>
        html.Append("<tr><th>").Append(name).Append("</th><td>").Append(Encode(text)).Append("</td></tr>");

    private static string Value(EnvironmentReading reading) =>
        reading.Text?.Text ?? (reading.Value is { } value
            ? $"{value.ToString("0.###", Spanish)} {reading.Unit}".Trim()
            : $"0x{reading.Raw:X}");

    private static string Presence(FaultStatusView status) => status.Presence switch
    {
        FaultPresence.Active => "Presente",
        FaultPresence.Pending => "Pendiente",
        FaultPresence.Stored => "Guardada",
        _ => "No producida",
    };

    private static string Name(SeverityLevel level) => level switch
    {
        SeverityLevel.High => "Alta",
        SeverityLevel.Medium => "Media",
        SeverityLevel.Low => "Baja",
        _ => "Informativa",
    };

    private static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("d 'de' MMMM 'de' yyyy, HH:mm", Spanish);

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
