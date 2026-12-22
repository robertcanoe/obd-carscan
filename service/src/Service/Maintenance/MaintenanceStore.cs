using Microsoft.Data.Sqlite;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Maintenance;

public sealed record MaintenanceEntry(
    long Id, DateOnly Date, int? Km, string Title, string? Parts, decimal? Cost, string? Notes, int? ServiceKind);

public sealed record EntryInput(
    DateOnly Date, int? Km, string Title, string? Parts, decimal? Cost, string? Notes, int? ServiceKind);

public sealed record Reminder(
    long Id, string Title, int? DueKm, DateOnly? DueDate, int? IntervalKm, int? IntervalMonths, DateOnly? DoneAt);

public sealed record ReminderInput(string Title, int? DueKm, DateOnly? DueDate, int? IntervalKm, int? IntervalMonths);

/// <param name="Unknown">Vence por kilómetros y no se sabe cuántos lleva el coche.</param>
public enum ReminderState
{
    Ok,
    Soon,
    Overdue,
    Unknown,
    Done,
}

public sealed record ReminderView(Reminder Reminder, ReminderState State, int? KmLeft, int? DaysLeft);

/// <param name="OdometerKm">El mayor kilometraje conocido: el del último escaneo o el de una entrada del libro.</param>
public sealed record MaintenanceView(
    IReadOnlyList<MaintenanceEntry> Entries, IReadOnlyList<ReminderView> Reminders, int? OdometerKm,
    DateTimeOffset? OdometerAt);

public sealed record ExportedReminder(
    string Title, int? DueKm, DateOnly? DueDate, int? IntervalKm, int? IntervalMonths, DateOnly? DoneAt);

/// <param name="Origin">Si el libro es el de un coche o el del simulador: solo se importa donde se exportó igual.</param>
public sealed record MaintenanceExport(
    int Version, DateTimeOffset ExportedAt, DataOrigin? Origin, IReadOnlyList<EntryInput> Entries,
    IReadOnlyList<ExportedReminder> Reminders);

public sealed record ImportResult(int Entries, int Reminders, int Skipped);

/// <summary>El libro de mantenimiento y sus recordatorios (F-42).</summary>
public sealed class MaintenanceStore(Database database, ScanStore scans, TimeProvider time)
{
    public const int SoonKm = 1000;
    public const int SoonDays = 30;

    /// <summary>La 1 no decía de dónde salía el libro.</summary>
    private const int ExportVersion = 2;
    private const int MaximumEntries = 5000;
    private const int MaximumReminders = 500;

    public MaintenanceView View()
    {
        if (scans.CurrentVehicle() is not { } vehicle)
        {
            return new([], [], null, null);
        }

        var entries = Entries(vehicle.Id);
        var (km, at) = Odometer(vehicle.Id, entries);
        var today = Today();
        var reminders = Reminders(vehicle.Id)
            .Select(r => Evaluate(r, km, today))
            .OrderBy(r => r.State == ReminderState.Done)
            .ThenBy(r => r.State != ReminderState.Overdue)
            .ThenBy(r => r.State != ReminderState.Soon)
            .ThenBy(r => r.DaysLeft ?? int.MaxValue)
            .ThenBy(r => r.KmLeft ?? int.MaxValue)
            .ToList();
        return new(entries, reminders, km, at);
    }

    public (MaintenanceEntry? Entry, string? Problem) Add(EntryInput input)
    {
        if (Check(input) is { } problem)
        {
            return (null, problem);
        }

        var vehicle = VehicleId();
        var id = database.Write(c => Insert(c, vehicle, input));
        return (Entry(id, input), null);
    }

    /// <returns>Null si se guardó; el problema, o «no existe».</returns>
    public (bool Found, string? Problem) Update(long id, EntryInput input)
    {
        if (Check(input) is { } problem)
        {
            return (true, problem);
        }

        var changed = database.Write(c => c.Execute(
            """
            UPDATE maintenance_entry SET date = $date, km = $km, title = $title, parts = $parts, cost = $cost,
                notes = $notes, service_kind = $kind WHERE id = $id
            """,
            [.. Values(input), ("$id", id)]));
        return (changed > 0, null);
    }

    public bool Delete(long id) =>
        database.Write(c => c.Execute("DELETE FROM maintenance_entry WHERE id = $id", ("$id", id))) > 0;

    public (Reminder? Reminder, string? Problem) AddReminder(ReminderInput input)
    {
        if (Check(input) is { } problem)
        {
            return (null, problem);
        }

        var vehicle = VehicleId();
        var id = database.Write(c => Insert(c, vehicle, input, null));
        return (new Reminder(id, input.Title.Trim(), input.DueKm, input.DueDate, input.IntervalKm,
            input.IntervalMonths, null), null);
    }

    public (bool Found, string? Problem) UpdateReminder(long id, ReminderInput input)
    {
        if (Check(input) is { } problem)
        {
            return (true, problem);
        }

        var changed = database.Write(c => c.Execute(
            """
            UPDATE reminder SET title = $title, due_km = $dueKm, due_date = $dueDate, interval_km = $intervalKm,
                interval_months = $intervalMonths WHERE id = $id
            """,
            ("$title", input.Title.Trim()), ("$dueKm", input.DueKm), ("$dueDate", Text(input.DueDate)),
            ("$intervalKm", input.IntervalKm), ("$intervalMonths", input.IntervalMonths), ("$id", id)));
        return (changed > 0, null);
    }

    public bool DeleteReminder(long id) =>
        database.Write(c => c.Execute("DELETE FROM reminder WHERE id = $id", ("$id", id))) > 0;

    /// <summary>
    /// Marca un recordatorio como hecho: si se repite, crea el siguiente a partir de esa fecha y kilometraje, y
    /// si se pide, lo anota en el libro.
    /// </summary>
    public (bool Found, string? Problem) Done(long id, DateOnly date, int? km, bool addEntry)
    {
        if (CheckDate(date) is { } badDate)
        {
            return (true, badDate);
        }

        if (km is < 0 or > 2_000_000)
        {
            return (true, "El kilometraje no es válido.");
        }

        return database.Write(c =>
        {
            var rows = c.Query(
                "SELECT vehicle_id, title, interval_km, interval_months, done_at FROM reminder WHERE id = $id",
                r => (Vehicle: r.GetInt64(0), Title: r.GetString(1), IntervalKm: (int?)r.LongOrNull(2),
                    IntervalMonths: (int?)r.LongOrNull(3), Done: r.TextOrNull(4)),
                ("$id", id));
            if (rows.Count == 0)
            {
                return (false, (string?)null);
            }

            var reminder = rows[0];
            if (reminder.Done is not null)
            {
                return (true, "Ya estaba marcado como hecho.");
            }

            if (reminder.IntervalKm is not null && km is null)
            {
                return (true, "Para programar el siguiente hace falta el kilometraje.");
            }

            c.Execute("UPDATE reminder SET done_at = $done WHERE id = $id", ("$done", Text(date)), ("$id", id));
            if (reminder.IntervalKm is not null || reminder.IntervalMonths is not null)
            {
                Insert(c, reminder.Vehicle, new ReminderInput(reminder.Title,
                    reminder.IntervalKm is { } everyKm ? km + everyKm : null,
                    reminder.IntervalMonths is { } months ? date.AddMonths(months) : null,
                    reminder.IntervalKm, reminder.IntervalMonths), null);
            }

            if (addEntry)
            {
                Insert(c, reminder.Vehicle, new EntryInput(date, km, reminder.Title, null, null, null, null));
            }

            return (true, null);
        });
    }

    public MaintenanceExport Export()
    {
        var vehicle = scans.CurrentVehicle();
        var entries = vehicle is null ? [] : Entries(vehicle.Id);
        var reminders = vehicle is null ? [] : Reminders(vehicle.Id);
        return new(ExportVersion, time.GetUtcNow(), database.Origin,
            entries.OrderBy(e => e.Date)
                .Select(e => new EntryInput(e.Date, e.Km, e.Title, e.Parts, e.Cost, e.Notes, e.ServiceKind)).ToList(),
            reminders.Select(r => new ExportedReminder(
                r.Title, r.DueKm, r.DueDate, r.IntervalKm, r.IntervalMonths, r.DoneAt)).ToList());
    }

    /// <summary>Añade lo que no esté ya; nunca borra ni cambia nada de lo que hay.</summary>
    public (ImportResult? Result, string? Problem) Import(MaintenanceExport data)
    {
        if (data.Version != ExportVersion || data.Entries is null || data.Reminders is null)
        {
            return (null, "No es una copia del libro que esta versión sepa leer.");
        }

        if (data.Origin != database.Origin)
        {
            return (null, data.Origin switch
            {
                DataOrigin.Simulated => "Es una copia del libro del simulador: no se mezcla con el de tu coche.",
                DataOrigin.Real => "Es una copia del libro de un coche: en el simulador no se importa.",
                _ => "La copia no dice si es del simulador o de un coche: no se importa.",
            });
        }

        if (data.Entries.Count > MaximumEntries || data.Reminders.Count > MaximumReminders)
        {
            return (null, "La copia es demasiado grande.");
        }

        foreach (var entry in data.Entries)
        {
            if (Check(entry) is { } problem)
            {
                return (null, $"Entrada «{entry.Title}»: {problem}");
            }
        }

        foreach (var reminder in data.Reminders)
        {
            var input = new ReminderInput(reminder.Title, reminder.DueKm, reminder.DueDate, reminder.IntervalKm,
                reminder.IntervalMonths);
            if (Check(input) is { } problem)
            {
                return (null, $"Recordatorio «{reminder.Title}»: {problem}");
            }
        }

        var vehicle = VehicleId();
        var known = Entries(vehicle).Select(e => (e.Date, e.Km, e.Title)).ToHashSet();
        var knownReminders = Reminders(vehicle).Select(r => (r.Title, r.DueKm, r.DueDate, r.DoneAt)).ToHashSet();
        return (database.Write(c =>
        {
            var entries = 0;
            var reminders = 0;
            foreach (var entry in data.Entries.Where(e => known.Add((e.Date, e.Km, e.Title.Trim()))))
            {
                Insert(c, vehicle, entry);
                entries++;
            }

            foreach (var r in data.Reminders.Where(r => knownReminders.Add((r.Title.Trim(), r.DueKm, r.DueDate, r.DoneAt))))
            {
                Insert(c, vehicle,
                    new ReminderInput(r.Title, r.DueKm, r.DueDate, r.IntervalKm, r.IntervalMonths), r.DoneAt);
                reminders++;
            }

            var skipped = data.Entries.Count + data.Reminders.Count - entries - reminders;
            return new ImportResult(entries, reminders, skipped);
        }), null);
    }

    private long VehicleId() => scans.CurrentOrNew().Id;

    private DateOnly Today() => DateOnly.FromDateTime(time.GetLocalNow().DateTime);

    private (int? Km, DateTimeOffset? At) Odometer(long vehicle, IReadOnlyList<MaintenanceEntry> entries)
    {
        var read = scans.LatestOdometer(vehicle);
        var written = entries.Where(e => e.Km is not null).OrderByDescending(e => e.Km).FirstOrDefault();
        if (written?.Km is { } km && (read is null || km > read.Value.Km))
        {
            return (km, new DateTimeOffset(written.Date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero));
        }

        return (read?.Km, read?.At);
    }

    private static ReminderView Evaluate(Reminder reminder, int? odometer, DateOnly today)
    {
        var kmLeft = reminder.DueKm - odometer;
        var daysLeft = reminder.DueDate?.DayNumber - today.DayNumber;
        var state = reminder.DoneAt is not null ? ReminderState.Done
            : kmLeft <= 0 || daysLeft < 0 ? ReminderState.Overdue
            : kmLeft <= SoonKm || daysLeft <= SoonDays ? ReminderState.Soon
            : reminder.DueKm is not null && odometer is null ? ReminderState.Unknown
            : ReminderState.Ok;
        return new ReminderView(reminder, state, kmLeft, daysLeft);
    }

    private IReadOnlyList<MaintenanceEntry> Entries(long vehicle) => database.Read(c => c.Query(
        """
        SELECT id, date, km, title, parts, cost, notes, service_kind FROM maintenance_entry
        WHERE vehicle_id = $vehicle ORDER BY date DESC, id DESC
        """,
        r => new MaintenanceEntry(r.GetInt64(0), Date(r.GetString(1)), (int?)r.LongOrNull(2), r.GetString(3),
            r.TextOrNull(4), r.IsDBNull(5) ? null : Math.Round((decimal)r.GetDouble(5), 2), r.TextOrNull(6),
            (int?)r.LongOrNull(7)),
        ("$vehicle", vehicle)));

    private IReadOnlyList<Reminder> Reminders(long vehicle) => database.Read(c => c.Query(
        """
        SELECT id, title, due_km, due_date, interval_km, interval_months, done_at FROM reminder
        WHERE vehicle_id = $vehicle ORDER BY id
        """,
        r => new Reminder(r.GetInt64(0), r.GetString(1), (int?)r.LongOrNull(2),
            r.TextOrNull(3) is { } due ? Date(due) : null, (int?)r.LongOrNull(4), (int?)r.LongOrNull(5),
            r.TextOrNull(6) is { } done ? Date(done) : null),
        ("$vehicle", vehicle)));

    private long Insert(SqliteConnection c, long vehicle, EntryInput input) => c.Insert(
        """
        INSERT INTO maintenance_entry(vehicle_id, date, km, title, parts, cost, notes, service_kind, created_at)
        VALUES ($vehicle, $date, $km, $title, $parts, $cost, $notes, $kind, $at)
        """,
        [.. Values(input), ("$vehicle", vehicle), ("$at", time.GetUtcNow().Stamp())]);

    private static long Insert(SqliteConnection c, long vehicle, ReminderInput input, DateOnly? doneAt) => c.Insert(
        """
        INSERT INTO reminder(vehicle_id, title, due_km, due_date, interval_km, interval_months, done_at)
        VALUES ($vehicle, $title, $dueKm, $dueDate, $intervalKm, $intervalMonths, $done)
        """,
        ("$vehicle", vehicle), ("$title", input.Title.Trim()), ("$dueKm", input.DueKm),
        ("$dueDate", Text(input.DueDate)), ("$intervalKm", input.IntervalKm),
        ("$intervalMonths", input.IntervalMonths), ("$done", Text(doneAt)));

    private static (string, object?)[] Values(EntryInput input) =>
    [
        ("$date", Text(input.Date)), ("$km", input.Km), ("$title", input.Title.Trim()), ("$parts", Blank(input.Parts)),
        ("$cost", input.Cost is { } cost ? (double)cost : null), ("$notes", Blank(input.Notes)),
        ("$kind", input.ServiceKind),
    ];

    private static MaintenanceEntry Entry(long id, EntryInput input) => new(
        id, input.Date, input.Km, input.Title.Trim(), Blank(input.Parts), input.Cost, Blank(input.Notes),
        input.ServiceKind);

    private static string? Check(EntryInput input) =>
        CheckTitle(input.Title)
        ?? CheckDate(input.Date)
        ?? (input.Km is < 0 or > 2_000_000 ? "El kilometraje no es válido." : null)
        ?? (input.Cost is < 0 or > 1_000_000 ? "El coste no es válido." : null)
        ?? (input.Parts?.Length > 2000 || input.Notes?.Length > 4000 ? "El texto es demasiado largo." : null)
        ?? (input.ServiceKind is < 0 or > 255 ? "El tipo de servicio no es válido." : null);

    private static string? Check(ReminderInput input) =>
        CheckTitle(input.Title)
        ?? (input.DueKm is null && input.DueDate is null ? "Indica a qué kilometraje o en qué fecha vence." : null)
        ?? (input.DueDate is { } date ? CheckDate(date) : null)
        ?? (input.DueKm is < 0 or > 2_000_000 ? "El kilometraje no es válido." : null)
        ?? (input.IntervalKm is < 1 or > 500_000 ? "El intervalo en kilómetros no es válido." : null)
        ?? (input.IntervalMonths is < 1 or > 240 ? "El intervalo en meses no es válido." : null);

    private static string? CheckTitle(string? title) =>
        string.IsNullOrWhiteSpace(title) || title.Length > 200 ? "Hace falta un título de hasta 200 caracteres." : null;

    private static string? CheckDate(DateOnly date) =>
        date.Year is < 1990 or > 2100 ? "La fecha no es válida." : null;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
