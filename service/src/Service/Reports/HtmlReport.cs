using System.Globalization;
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
/// Informe de un escaneo (T-209). No incluye el bastidor salvo que se pida, ni números de serie.
/// </summary>
public static class HtmlReport
{
    private static readonly CultureInfo Spanish = ReportPage.Spanish;

    public static string Write(ScanView scan, string? vin, DateTimeOffset generatedAt, DataOrigin origin)
    {
        var page = new ReportPage($"Informe de diagnóstico {scan.Car.Chassis}", $"Informe de diagnóstico · {scan.Car.Name}", origin);
        var html = page.Html;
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
        if (scan.Note is not null)
        {
            Row(html, "Nota", scan.Note);
        }

        if (scan.Problem is not null)
        {
            html.Append("<tr><th>Aviso</th><td>").Append(Encode(scan.Problem)).Append("</td></tr>");
        }

        html.Append("</table>");
        Summary(html, scan);
        foreach (var module in Installed(scan))
        {
            Module(html, module, scan.Car.NeedsBmwData);
        }

        if (scan.Modules.Where(m => m.Status == ResultStatus.NotInstalled).Select(m => m.ShortName).ToList()
            is { Count: > 0 } absent)
        {
            html.Append("<p class=\"muted\">No contestan, y puede que este coche no los lleve: ")
                .Append(Encode(string.Join(", ", absent))).Append('.');
            if (scan.Car.Unread is { } unread)
            {
                html.Append(' ').Append(Encode(unread));
            }

            html.Append("</p>");
        }

        html.Append("<footer><p>Gravedad (orientativa): ");
        html.AppendJoin(" ", SeverityRule.Explanation.Select(l => $"<b>{Name(l.Level)}</b>: {Encode(l.Description)}"));
        html.Append("</p><p>").Append(scan.Car.NeedsBmwData
                ? "Traducciones propias automáticas, sin revisión humana; el texto original de BMW aparece debajo."
                : "Los códigos del motor son los de la norma OBD-II, con un texto propio sin revisión humana. De los números de las " +
                  "demás centralitas el fabricante no publica el significado.")
            .Append(" Lecturas pendientes de contrastar con el coche y con una herramienta independiente.</p></footer>");
        return page.Finish();
    }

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

    /// <param name="bmw">Con las tablas de BMW se reconoce la variante; las demás centralitas dicen su nombre y su programa.</param>
    private static void Module(StringBuilder html, ModuleView module, bool bmw)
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

        if (bmw)
        {
            identification.Add(module.Sgbd is { } sgbd ? $"variante {sgbd}" : "no identificado");
        }
        else if (module.Identification is { } identity)
        {
            identification.AddRange(identity.SoftwareVersions.Select(s => $"programa {s}"));
            identification.AddRange(identity.Name is { } name ? [name] : Array.Empty<string>());
        }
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
            Fault(html, fault, bmw);
        }
    }

    private static void Fault(StringBuilder html, FaultView fault, bool bmw)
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
            .Append(fault.Status.WarningLamp ? " · puede encender un testigo" : "")
            .Append(fault.Status.Permanent ? " · permanente: solo la quita el propio coche" : "").Append(" · gravedad ")
            .Append(Name(fault.Severity.Level).ToLowerInvariant()).Append("</td></tr>");
        if (fault.Hint is { } hint)
        {
            Row(html, "Qué significa", hint);
        }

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
                .Append(Encode(pcode.Text.Text)).Append("</td></tr>");
        }

        if (Urgency(fault.Urgency) is { } urgency)
        {
            Row(html, "Qué pide BMW", urgency);
        }

        html.Append("<tr><th>Apariciones</th><td>")
            .Append(fault.Frequency?.ToString(Spanish) ?? "no disponible").Append("</td></tr>");
        if (fault.Records.Count == 0)
        {
            html.Append("<tr><th>Detalle</th><td>").Append(Encode((bmw ? null : fault.DetailProblem) ?? "no disponible")).Append("</td></tr>");
        }
        else
        {
            html.Append("<tr><th>Kilometraje</th><td>")
                .Append(Encode(string.Join(", ", fault.Records.Select(r =>
                    r.MileageKm is { } km ? $"{km.ToString("N0", Spanish)} km" : "no lo guardó"))))
                .Append("</td></tr>");
            if (!bmw && fault.DetailProblem is { } caution)
            {
                Row(html, "Aviso", caution);
            }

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

    /// <summary>Lo que pide BMW al conductor (tabla <c>FEHLERKLASSE</c>).</summary>
    private static string? Urgency(int? value) => value switch
    {
        1 => "Revisarla en la próxima visita al taller",
        2 => "Revisarla en la próxima parada",
        4 => "Revisarla de inmediato",
        _ => null,
    };

    internal static string Presence(FaultStatusView status) => status.Presence switch
    {
        FaultPresence.Active => "Presente",
        FaultPresence.Pending => "Pendiente",
        FaultPresence.Stored => "Guardada",
        _ => "No producida",
    };

    internal static string Name(SeverityLevel level) => level switch
    {
        SeverityLevel.High => "Alta",
        SeverityLevel.Medium => "Media",
        SeverityLevel.Low => "Baja",
        _ => "Informativa",
    };

    private static string Date(DateTimeOffset at) => ReportPage.Date(at);

    private static string Encode(string text) => ReportPage.Encode(text);
}
