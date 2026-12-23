using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using ObdCarScan.Service.Backup;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Scans;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Api;

/// <summary>Copia y restauración de los datos (T-702).</summary>
internal static class BackupEndpoints
{
    public static void MapBackupApi(RouteGroupBuilder api, RouteGroupBuilder control)
    {
        api.MapGet("/backup", Results<FileStreamHttpResult, Conflict<ErrorResponse>> (
            BackupService backup, LogStore log, Database database, TimeProvider time) =>
        {
            try
            {
                var copy = backup.Export();
                log.Audit(BackupService.Exported, new { });
                return TypedResults.File(copy, "application/vnd.sqlite3",
                    database.Origin.FileName($"obd-carscan-copia-{time.GetLocalNow():yyyy-MM-dd}.sqlite"));
            }
            catch (BackupException e)
            {
                return TypedResults.Conflict(new ErrorResponse(e.Message));
            }
        });

        api.MapGet("/backup/status", (BackupService backup) => TypedResults.Ok(backup.Status()));

        control.MapPost("/backup/restore",
            async Task<Results<Ok<RestoreSummary>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>>> (
                HttpContext context, BackupService backup, DiagnosisSession session, ScanService scans,
                OperationService operations, RecordingService recordings, ThresholdMonitor thresholds, LogStore log) =>
            {
                if (session.Snapshot.WantsConnection || scans.Running || operations.Busy || recordings.Current is not null)
                {
                    return TypedResults.Conflict(new ErrorResponse("Desconecta el coche antes de restaurar."));
                }

                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
                {
                    limit.MaxRequestBodySize = BackupService.MaximumBytes;
                }

                try
                {
                    var summary = await backup.Restore(context.Request.Body, context.RequestAborted);
                    thresholds.Reload();
                    log.Audit(BackupService.Restored, summary);
                    return TypedResults.Ok(summary);
                }
                catch (BackupException e)
                {
                    return TypedResults.BadRequest(new ErrorResponse(e.Message));
                }
            });
    }
}
