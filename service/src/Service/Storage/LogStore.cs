using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;

namespace ObdCarScan.Service.Storage;

public sealed record AuditEntry(long Id, DateTimeOffset At, string Kind, JsonElement Detail);

public sealed record TelegramRecord(
    long Id, DateTimeOffset At, string? JobId, string? JobKind, int Address, string Addressing, string Request,
    string? Response, string Status, int? Nrc, double DurationMs, string? Error);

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

    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web);
}
