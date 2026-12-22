using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;

namespace ObdCarScan.Service.Storage;

public sealed record AuditEntry(long Id, DateTimeOffset At, string Kind, JsonElement Detail);

public sealed record TelegramRecord(
    long Id, DateTimeOffset At, string? JobId, string? JobKind, int Address, string Addressing, string Request,
    string? Response, string Status, int? Nrc, double DurationMs, string? Error);

/// <summary>Cuántas veces se ha enviado una petición y qué ha pasado con ella.</summary>
/// <param name="Ok">Con respuesta positiva.</param>
/// <param name="Rejected">La centralita contestó que no.</param>
/// <param name="Silent">Sin respuesta.</param>
/// <param name="Damaged">Con una respuesta que no se puede dar por buena.</param>
/// <param name="CableError">El cable o el puerto fallaron.</param>
public sealed record RequestCount(
    string Request, string Addressing, int Sent, int Ok, int Rejected, int Silent, int Damaged, int CableError, double AverageMs);

/// <summary>Telegramas y auditoría (T-108). Solo se insertan.</summary>
/// <remarks>
/// Que no se pueda anotar algo (disco lleno, base bloqueada) no interrumpe lo que se está haciendo: cortar una escritura a
/// medias, o perder su resultado, sería peor. Se dice en la consola. Lo que sí impide escribir en el coche es no poder
/// anotar antes que se va a hacer, y de eso se encarga <see cref="Operations.OperationLog"/>.
/// </remarks>
public sealed partial class LogStore(Database database, TimeProvider time, ILogger<LogStore> logger)
{
    public void Telegram(Exchange exchange, Addressing addressing, string? jobId, string? jobKind) =>
        Write(c => c.Execute(
            """
            INSERT INTO telegram(at, job_id, job_kind, address, addressing, request_hex, response_hex, status, nrc,
                duration_ms, error)
            VALUES ($at, $job, $kind, $address, $addressing, $request, $response, $status, $nrc, $duration, $error)
            """,
            ("$at", exchange.StartedAt.Stamp()), ("$job", jobId), ("$kind", jobKind), ("$address", (int)exchange.Address),
            ("$addressing", addressing == Addressing.Functional ? "functional" : "physical"),
            ("$request", Convert.ToHexString(exchange.Request)),
            ("$response", exchange.Response is null ? null : Convert.ToHexString(exchange.Response)),
            ("$status", exchange.Status.ToString()), ("$nrc", (int?)exchange.NegativeResponseCode),
            ("$duration", exchange.Duration.TotalMilliseconds), ("$error", exchange.Error)));

    public void Audit(string kind, object detail) =>
        Write(c => c.Execute(
            "INSERT INTO audit(at, kind, detail) VALUES ($at, $kind, $detail)",
            ("$at", time.GetUtcNow().Stamp()), ("$kind", kind), ("$detail", JsonSerializer.Serialize(detail, JsonOptions))));

    private void Write(Action<SqliteConnection> change)
    {
        try
        {
            database.Write(change);
        }
        catch (SqliteException e)
        {
            LogNotWritten(logger, e.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "No se ha podido anotar en el registro: {Reason}")]
    private static partial void LogNotWritten(ILogger logger, string reason);

    public IReadOnlyList<AuditEntry> RecentAudit(int limit) => database.Read(c => c.Query(
        "SELECT id, at, kind, detail FROM audit ORDER BY id DESC LIMIT $limit",
        r => new AuditEntry(r.GetInt64(0), r.Time(1), r.GetString(2), JsonDocument.Parse(r.GetString(3)).RootElement.Clone()),
        ("$limit", limit)));

    public IReadOnlyList<TelegramRecord> Telegrams(int limit, string? jobId = null) => database.Read(c => c.Query(
        """
        SELECT id, at, job_id, job_kind, address, addressing, request_hex, response_hex, status, nrc, duration_ms, error
        FROM telegram WHERE $job IS NULL OR job_id = $job ORDER BY id DESC LIMIT $limit
        """,
        r => new TelegramRecord(r.GetInt64(0), r.Time(1), r.TextOrNull(2), r.TextOrNull(3), r.GetInt32(4),
            r.GetString(5), r.GetString(6), r.TextOrNull(7), r.GetString(8), (int?)r.LongOrNull(9), r.GetDouble(10),
            r.TextOrNull(11)),
        ("$limit", limit), ("$job", jobId)));

    /// <summary>Todo lo anotado, contado por petición exacta.</summary>
    public IReadOnlyList<RequestCount> RequestCounts() => database.Read(c => c.Query(
        """
        SELECT request_hex, addressing, COUNT(*), SUM(status = 'Ok'), SUM(status = 'Rejected'),
            SUM(status IN ('NoResponse', 'StillBusy')), SUM(status = 'CommError'), SUM(status = 'CableError'), AVG(duration_ms)
        FROM telegram GROUP BY request_hex, addressing ORDER BY request_hex
        """,
        r => new RequestCount(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
            r.GetInt32(6), r.GetInt32(7), r.GetDouble(8))));

    /// <summary>Las últimas peticiones que no se contestaron bien, la más reciente primero.</summary>
    public IReadOnlyList<TelegramRecord> Failures(int limit) => database.Read(c => c.Query(
        """
        SELECT id, at, job_id, job_kind, address, addressing, request_hex, status, duration_ms, error
        FROM telegram WHERE status NOT IN ('Ok', 'Rejected') ORDER BY id DESC LIMIT $limit
        """,
        r => new TelegramRecord(r.GetInt64(0), r.Time(1), r.TextOrNull(2), r.TextOrNull(3), r.GetInt32(4), r.GetString(5),
            r.GetString(6), null, r.GetString(7), null, r.GetDouble(8), r.TextOrNull(9)),
        ("$limit", limit)));

    /// <summary>Cuántas anotaciones hay en total: lo que se exporta puede no llevarlas todas.</summary>
    public (long Audit, long Telegrams) Totals() => database.Read(c => (
        c.Query("SELECT COUNT(*) FROM audit", r => r.GetInt64(0)).Single(),
        c.Query("SELECT COUNT(*) FROM telegram", r => r.GetInt64(0)).Single()));

    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web);
}
