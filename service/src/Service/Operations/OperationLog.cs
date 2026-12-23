using System.Text.Json;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Operations;

/// <summary>El último borrado de un módulo, para poder verlo también después de recargar o reiniciar.</summary>
public sealed record LastOperation(string Id, DateTimeOffset At, int Address, OperationResult Result);

/// <summary>
/// Las escrituras, paso a paso y solo de inserción. Lo primero que se anota es que se va a enviar: si el programa se corta,
/// al volver se sabe que algo pudo llegar a la centralita.
/// </summary>
public sealed class OperationLog(Database database, TimeProvider time)
{
    private const string Sending = "sending";
    private const string Finished = "result";

    private sealed record SendingDetail(string Module, long CopyScanId);

    /// <summary>Anota que se va a enviar. Si no se puede, la excepción impide el envío.</summary>
    public void WillSend(string id, byte address, string module, long copyScanId) =>
        Insert(id, Sending, address, new SendingDetail(module, copyScanId));

    public void Finish(string id, byte address, OperationResult result) => Insert(id, Finished, address, result);

    /// <param name="vehicleId">El coche en el que se hizo: lo dice la copia que se guardó antes de borrar.</param>
    public LastOperation? Last(byte address, long vehicleId) => database.Read(c => c.Query(
        """
        SELECT e.operation_id, e.at, e.detail FROM operation_event e
        JOIN scan s ON s.id = json_extract(e.detail, '$.copyScanId')
        WHERE e.stage = $stage AND e.address = $address AND s.vehicle_id = $vehicle ORDER BY e.id DESC LIMIT 1
        """,
        r => new LastOperation(r.GetString(0), r.Time(1), address,
            JsonSerializer.Deserialize<OperationResult>(r.GetString(2), ApiJson.Options)!),
        ("$stage", Finished), ("$address", (int)address), ("$vehicle", vehicleId)).FirstOrDefault());

    /// <summary>Da por desconocido lo que se envió y no llegó a terminar porque el programa se cerró.</summary>
    /// <returns>Los módulos afectados.</returns>
    public IReadOnlyList<string> CloseInterrupted()
    {
        var open = database.Read(c => c.Query(
            """
            SELECT operation_id, address, detail FROM operation_event s WHERE stage = $sending
                AND NOT EXISTS (SELECT 1 FROM operation_event r WHERE r.operation_id = s.operation_id AND r.stage = $result)
            ORDER BY id
            """,
            r => (Id: r.GetString(0), Address: (byte)r.GetInt64(1),
                Detail: JsonSerializer.Deserialize<SendingDetail>(r.GetString(2), ApiJson.Options)!),
            ("$sending", Sending), ("$result", Finished)));
        foreach (var (id, address, detail) in open)
        {
            Finish(id, address, new OperationResult(OperationOutcome.Unknown,
                $"El programa se cerró mientras borraba las averías de {detail.Module}: no se sabe si la centralita llegó a " +
                "borrarlas. Escanea el módulo para ver cómo quedó.", [], detail.CopyScanId, null));
        }

        return [.. open.Select(o => o.Detail.Module)];
    }

    private void Insert<T>(string id, string stage, byte address, T detail) => database.Write(c => c.Execute(
        """
        INSERT INTO operation_event(operation_id, at, stage, kind, address, detail)
        VALUES ($id, $at, $stage, $kind, $address, $detail)
        """,
        ("$id", id), ("$at", time.GetUtcNow().Stamp()), ("$stage", stage), ("$kind", OperationService.ClearFaults),
        ("$address", (int)address), ("$detail", JsonSerializer.Serialize(detail, ApiJson.Options))));
}
