using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Maintenance;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Reports;

/// <summary>El libro de mantenimiento para imprimir o enseñar: lo que se ha hecho y lo que queda pendiente.</summary>
public static class MaintenanceReport
{
    public static string Write(MaintenanceView book, CarModel car, DateTimeOffset generatedAt, DataOrigin origin)
    {
        var page = new ReportPage($"Libro de mantenimiento {car.Chassis}", $"Libro de mantenimiento · {car.Name}", origin);
        page.Paragraph($"Informe del {ReportPage.Date(generatedAt)} · OBD CarScan {AppInfo.Version}", "muted");
        page.Facts(
            ("Kilometraje conocido", book.OdometerKm is { } km ? Km(km) : "no disponible"),
            ("Entradas", $"{book.Entries.Count}"),
            ("Gasto anotado", book.Entries.Any(e => e.Cost is not null) ? Euros(book.Entries.Sum(e => e.Cost ?? 0)) : null));
        page.Heading("Qué se ha hecho");
        if (book.Entries.Count == 0)
        {
            page.Paragraph("Todavía no hay nada anotado.");
        }
        else
        {
            page.Table(["Fecha", "Kilómetros", "Qué se hizo", "Piezas", "Coste", "Notas"],
                book.Entries.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id).Select(e => (IReadOnlyList<string?>)
                [
                    Day(e.Date), e.Km is { } at ? Km(at) : null, e.Title, e.Parts, e.Cost is { } cost ? Euros(cost) : null, e.Notes,
                ]));
        }

        var pending = book.Reminders.Where(r => r.State != ReminderState.Done).ToList();
        if (pending.Count > 0)
        {
            page.Heading("Recordatorios pendientes");
            page.Table(["Qué", "A los km", "Fecha", "Estado"], pending.Select(r => (IReadOnlyList<string?>)
            [
                r.Reminder.Title, r.Reminder.DueKm is { } due ? Km(due) : null, r.Reminder.DueDate is { } date ? Day(date) : null,
                r.State switch
                {
                    ReminderState.Overdue => "vencido",
                    ReminderState.Soon => "pronto",
                    ReminderState.Unknown => "no se sabe: falta el kilometraje",
                    _ => "al día",
                },
            ]));
        }

        page.Html.Append("<footer>");
        page.Paragraph("Lo ha anotado el dueño del coche. No se incluye el bastidor.");
        page.Html.Append("</footer>");
        return page.Finish();
    }

    private static string Km(int km) => $"{km.ToString("N0", ReportPage.Spanish)} km";

    private static string Euros(decimal amount) => $"{amount.ToString("N2", ReportPage.Spanish)} €";

    private static string Day(DateOnly day) => day.ToString("dd/MM/yyyy", ReportPage.Spanish);
}
