using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Service.Storage;

public sealed record AuditEntry(long Id, DateTimeOffset At, string Kind, JsonElement Detail);

/// <param name="Resent">Se perdió su eco y se envió dos veces.</param>
/// <param name="Car">A qué coche se le preguntó; null si se anotó antes de la 2.3.0.</param>
public sealed record TelegramRecord(
    long Id, DateTimeOffset At, string? JobId, string? JobKind, int Address, string Addressing, string Request,
    string? Response, string Status, int? Nrc, double DurationMs, string? Error, bool Resent, string? Car);

/// <summary>Cuántas veces se ha enviado una petición y qué ha pasado con ella.</summary>
/// <param name="Sent">Las que han salido por el cable: una pregunta a todas las centralitas es una, contesten las que contesten.</param>
/// <param name="Ok">Con respuesta positiva.</param>
/// <param name="Rejected">La centralita contestó que no.</param>
/// <param name="Silent">Sin respuesta.</param>
/// <param name="Damaged">Con una respuesta que no se puede dar por buena.</param>
/// <param name="CableError">El cable o el puerto fallaron.</param>
/// <param name="Resent">Se perdió su eco y se repitieron: aunque al final salieran bien, dicen algo del cable.</param>
public sealed record RequestCount(
    string Request, string Addressing, int Sent, int Ok, int Rejected, int Silent, int Damaged, int CableError, int Resent,
    double AverageMs);

/// <summary>Telegramas y auditoría (T-108). Solo se insertan.</summary>
/// <remarks>
/// Que no se pueda anotar algo (disco lleno, base bloqueada) no interrumpe lo que se está haciendo: cortar una escritura a
/// medias, o perder su resultado, sería peor. Se dice en la consola. Lo que sí impide escribir en el coche es no poder
/// anotar antes que se va a hacer, y de eso se encarga <see cref="Operations.OperationLog"/>.
/// </remarks>
public sealed partial class LogStore(Database database, TimeProvider time, ILogger<LogStore> logger)
{
    public void Telegram(Exchange exchange, Addressing addressing, CarModel car, string? jobId, string? jobKind) =>
        Write(c => c.Execute(
            """
            INSERT INTO telegram(at, job_id, job_kind, address, addressing, request_hex, response_hex, status, nrc,
                duration_ms, error, resent, model)
            VALUES ($at, $job, $kind, $address, $addressing, $request, $response, $status, $nrc, $duration, $error, $resent, $model)
            """,
            ("$at", exchange.StartedAt.Stamp()), ("$job", jobId), ("$kind", jobKind), ("$address", (int)exchange.Address),
            ("$addressing", addressing == Addressing.Functional ? "functional" : "physical"),
            ("$request", Convert.ToHexString(exchange.Request)),
            ("$response", exchange.Response is null ? null : Convert.ToHexString(exchange.Response)),
            ("$status", exchange.Status.ToString()), ("$nrc", (int?)exchange.NegativeResponseCode),
            ("$duration", exchange.Duration.TotalMilliseconds), ("$error", exchange.Error), ("$resent", exchange.Resent ? 1 : 0),
            ("$model", car.Id)));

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
        SELECT id, at, job_id, job_kind, address, addressing, request_hex, response_hex, status, nrc, duration_ms, error, resent,
            model
        FROM telegram WHERE $job IS NULL OR job_id = $job ORDER BY id DESC LIMIT $limit
        """,
        r => new TelegramRecord(r.GetInt64(0), r.Time(1), r.TextOrNull(2), r.TextOrNull(3), r.GetInt32(4),
            r.GetString(5), r.GetString(6), r.TextOrNull(7), r.GetString(8), (int?)r.LongOrNull(9), r.GetDouble(10),
            r.TextOrNull(11), r.LongOrNull(12) == 1, r.TextOrNull(13)),
        ("$limit", limit), ("$job", jobId)));

    /// <summary>Lo anotado de un coche. Lo de antes de la 2.3.0 no dice de cuál era: cuenta en los dos BMW, que eran los que había.</summary>
    private const string OfThisCar = "(model = $model OR (model IS NULL AND $old))";

    private static (string, object?)[] Of(CarModel car) => [("$model", car.Id), ("$old", car.Cable == CableKind.KDcan ? 1 : 0)];

    /// <summary>Todo lo anotado de un coche, contado por petición exacta.</summary>
    /// <remarks>De una pregunta a todas se anota cada respuesta, con la misma hora: la del único envío.</remarks>
    public IReadOnlyList<RequestCount> RequestCounts(CarModel car) => database.Read(c => c.Query(
        $"""
        SELECT request_hex, addressing, IIF(addressing = 'functional', COUNT(DISTINCT at), COUNT(*)),
            SUM(status = 'Ok'), SUM(status = 'Rejected'),
            SUM(status IN ('NoResponse', 'StillBusy')), SUM(status = 'CommError'), SUM(status = 'CableError'),
            IIF(addressing = 'functional', COUNT(DISTINCT IIF(resent = 1, at, NULL)), SUM(IFNULL(resent, 0))), AVG(duration_ms)
        FROM telegram WHERE {OfThisCar} GROUP BY request_hex, addressing ORDER BY request_hex
        """,
        r => new RequestCount(r.GetString(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5),
            r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetDouble(9)),
        Of(car)));

    /// <summary>Las últimas peticiones a un coche que no se contestaron bien, la más reciente primero.</summary>
    public IReadOnlyList<TelegramRecord> Failures(CarModel car, int limit) => database.Read(c => c.Query(
        $"""
        SELECT id, at, job_id, job_kind, address, addressing, request_hex, status, duration_ms, error, resent, model
        FROM telegram WHERE status NOT IN ('Ok', 'Rejected') AND {OfThisCar} ORDER BY id DESC LIMIT $limit
        """,
        r => new TelegramRecord(r.GetInt64(0), r.Time(1), r.TextOrNull(2), r.TextOrNull(3), r.GetInt32(4), r.GetString(5),
            r.GetString(6), null, r.GetString(7), null, r.GetDouble(8), r.TextOrNull(9), r.LongOrNull(10) == 1, r.TextOrNull(11)),
        [.. Of(car), ("$limit", limit)]));

    /// <summary>Cuántas anotaciones hay en total: lo que se exporta puede no llevarlas todas.</summary>
    public (long Audit, long Telegrams) Totals() => database.Read(c => (
        c.Query("SELECT COUNT(*) FROM audit", r => r.GetInt64(0)).Single(),
        c.Query("SELECT COUNT(*) FROM telegram", r => r.GetInt64(0)).Single()));

    internal static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web);
}
