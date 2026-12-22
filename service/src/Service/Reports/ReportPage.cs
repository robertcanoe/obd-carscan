using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Reports;

/// <summary>
/// La página de cualquier informe: HTML autocontenido, sin nada que se descargue de fuera, para guardar o imprimir a PDF desde el
/// navegador. Uno del simulador lo dice en el título, arriba y abajo: no se puede confundir.
/// </summary>
internal sealed class ReportPage
{
    public static readonly CultureInfo Spanish = SpanishCulture.Value;

    /// <summary>Las letras con acento se quedan como son: la página está en UTF-8 y así se puede buscar en ella.</summary>
    private static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    private const string Style = """
        body{font:14px/1.45 system-ui,sans-serif;margin:24px;color:#161616;max-width:900px}
        h1{font-size:22px;margin:0 0 4px}h2{font-size:17px;margin:24px 0 6px;border-bottom:2px solid #c77700}
        table{border-collapse:collapse;width:100%;margin:6px 0}
        th,td{border:1px solid #ccc;padding:4px 8px;text-align:left;vertical-align:top}
        th{background:#f3f3f3}.muted{color:#666}.original{color:#555;font-style:italic}
        .simulated{border:3px solid #b00020;color:#b00020;font-weight:bold;font-size:16px;padding:10px;margin:0 0 14px}
        .good{color:#17603d;font-weight:bold}.bad{color:#a8221b;font-weight:bold}.hex{font-family:ui-monospace,monospace}
        .fault{break-inside:avoid;margin:10px 0}footer{margin-top:28px;font-size:12px;color:#555}
        @media print{body{margin:0}}
        """;

    private readonly bool _simulated;

    /// <param name="title">El de la pestaña, que es también el nombre con el que se guarda el PDF.</param>
    public ReportPage(string title, string heading, DataOrigin origin)
    {
        _simulated = origin == DataOrigin.Simulated;
        Html.Append("<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><title>")
            .Append(_simulated ? "SIMULADO · " : "").Append(Encode(title)).Append("</title><style>").Append(Style)
            .Append("</style></head><body>");
        Simulated();
        Html.Append("<h1>").Append(_simulated ? "SIMULADO · " : "").Append(Encode(heading)).Append("</h1>");
    }

    public StringBuilder Html { get; } = new();

    public string Finish()
    {
        Simulated();
        return Html.Append("</body></html>").ToString();
    }

    private void Simulated()
    {
        if (_simulated)
        {
            Html.Append("<p class=\"simulated\">").Append(Encode(DataOrigins.Notice)).Append("</p>");
        }
    }

    public void Heading(string text) => Html.Append("<h2>").Append(Encode(text)).Append("</h2>");

    public void Paragraph(string text, string? style = null) =>
        Html.Append(style is null ? "<p>" : $"<p class=\"{style}\">").Append(Encode(text)).Append("</p>");

    /// <summary>Una tabla de dos columnas: qué es y cuánto vale. Lo que no se sabe no se enseña.</summary>
    public void Facts(params (string Name, string? Value)[] facts)
    {
        Html.Append("<table>");
        foreach (var (name, value) in facts.Where(f => f.Value is not null))
        {
            Html.Append("<tr><th style=\"width:180px\">").Append(Encode(name)).Append("</th><td>").Append(Encode(value!))
                .Append("</td></tr>");
        }

        Html.Append("</table>");
    }

    public void Table(IReadOnlyList<string> columns, IEnumerable<IReadOnlyList<string?>> rows)
    {
        Html.Append("<table><tr>");
        foreach (var column in columns)
        {
            Html.Append("<th>").Append(Encode(column)).Append("</th>");
        }

        Html.Append("</tr>");
        foreach (var row in rows)
        {
            Html.Append("<tr>");
            foreach (var cell in row)
            {
                Html.Append("<td>").Append(Encode(cell ?? "—")).Append("</td>");
            }

            Html.Append("</tr>");
        }

        Html.Append("</table>");
    }

    public static string Date(DateTimeOffset at) => at.ToLocalTime().ToString("d 'de' MMMM 'de' yyyy, HH:mm", Spanish);

    public static string Encode(string text) => Encoder.Encode(text);
}
