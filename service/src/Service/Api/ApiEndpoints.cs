using Microsoft.AspNetCore.Http.HttpResults;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Scans;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Telemetry;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Api;

public static class ApiEndpoints
{
    private const string BmwFolderKey = "bmwFolder";
    private const int ExportLimit = 20_000;

    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        var control = app.MapGroup("/api").AddEndpointFilter<ControllerOnly>();

        api.MapGet("/session", (AppState state) => TypedResults.Ok(state.Current()));

        control.MapPost("/session/connect", async Task<Results<Ok<SessionSnapshot>, BadRequest<ErrorResponse>>> (
            ConnectRequest request, DiagnosisWorker worker, DiagnosisSession session) =>
        {
            try
            {
                return TypedResults.Ok(await worker.Run("connect", JobPriority.Read, () =>
                {
                    session.Connect(request.Port);
                    return session.Snapshot;
                }));
            }
            catch (ArgumentException e)
            {
                return TypedResults.BadRequest(new ErrorResponse(e.Message));
            }
        });

        control.MapPost("/session/disconnect", async (
            DiagnosisWorker worker, DiagnosisSession session, ScanService scans, TelemetryService telemetry) =>
        {
            scans.Cancel();
            telemetry.Unsubscribe();
            return TypedResults.Ok(await worker.Run("disconnect", JobPriority.Stop, () =>
            {
                session.Disconnect();
                return session.Snapshot;
            }));
        });

        api.MapGet("/ports", (IPortScanner ports) => TypedResults.Ok(ports.Scan()));

        api.MapGet("/profile", (ProfileManager profile) => TypedResults.Ok(profile.Status));

        control.MapPost("/profile/generate", Results<Accepted, Conflict<ErrorResponse>> (
            ProfileManager profile, IHostApplicationLifetime lifetime) =>
            profile.StartGeneration(cancellationToken: lifetime.ApplicationStopping)
                ? TypedResults.Accepted("/api/profile")
                : TypedResults.Conflict(new ErrorResponse("Ya se está generando.")));

        api.MapGet("/settings", (SettingsStore settings, ProfileManager profile, DiagnosisSession session) =>
            TypedResults.Ok(Settings(settings, profile, session)));

        control.MapPut("/settings", Results<Ok<SettingsResponse>, BadRequest<ErrorResponse>> (
            SettingsRequest request, SettingsStore settings, ProfileManager profile, DiagnosisSession session,
            LogStore log) =>
        {
            if (!string.IsNullOrWhiteSpace(request.BmwFolder) && !Directory.Exists(request.BmwFolder))
            {
                return TypedResults.BadRequest(new ErrorResponse("Esa carpeta no existe."));
            }

            settings.Set(BmwFolderKey, string.IsNullOrWhiteSpace(request.BmwFolder) ? null : request.BmwFolder);
            log.Audit("ajustes", new { carpetaBmw = !string.IsNullOrWhiteSpace(request.BmwFolder) });
            return TypedResults.Ok(Settings(settings, profile, session));
        });

        control.MapPost("/scans", (ScanService scans) =>
            TypedResults.Accepted("/api/scans", new JobStarted(scans.Start())));

        control.MapDelete("/scans/current", Results<NoContent, NotFound> (ScanService scans) =>
            scans.Cancel() ? TypedResults.NoContent() : TypedResults.NotFound());

        api.MapGet("/scans", (ScanStore store) => TypedResults.Ok(store.List()));

        api.MapGet("/scans/{id:long}", Results<Ok<ScanView>, NotFound> (long id, ScanStore store) =>
            store.Get(id) is { } scan ? TypedResults.Ok(ScanView.From(scan)) : TypedResults.NotFound());

        control.MapPut("/telemetry", Results<NoContent, Conflict<ErrorResponse>> (
            TelemetryRequest request, TelemetryService telemetry) =>
            telemetry.Subscribe(request.Parameters) is { } problem
                ? TypedResults.Conflict(new ErrorResponse(problem))
                : TypedResults.NoContent());

        control.MapDelete("/telemetry", (TelemetryService telemetry) =>
        {
            telemetry.Unsubscribe();
            return TypedResults.NoContent();
        });

        api.MapGet("/audit", (LogStore log, int? limit) =>
            TypedResults.Ok(log.RecentAudit(Math.Clamp(limit ?? 200, 1, 1000))));

        api.MapGet("/audit/export", (LogStore log, ScanStore store, TimeProvider time) =>
        {
            var vins = store.CurrentVehicle()?.Vin is { } vin ? new[] { vin } : [];
            var telegrams = log.Telegrams(ExportLimit).Reverse().Select(t => new ExportedTelegram(t.At, t.JobId,
                t.JobKind, t.Address.ToString("X2"), t.Addressing, t.Request,
                Redaction.Response(t.Request, t.Response, vins), t.Status, t.Nrc, t.DurationMs, t.Error)).ToList();
            return TypedResults.Ok(new AuditExport(time.GetUtcNow(), AppInfo.Version,
                log.RecentAudit(ExportLimit).Reverse().ToList(), telegrams));
        });
    }

    private static SettingsResponse Settings(SettingsStore settings, ProfileManager profile, DiagnosisSession session)
    {
        var folder = settings.Get<string>(BmwFolderKey);
        var sgbds = session.KnownModules.Select(session.SgbdAt).OfType<string>().ToList();
        return new SettingsResponse(folder, BmwFiles.Missing(folder, profile.Store, sgbds));
    }
}

/// <summary>El estado que la interfaz necesita al arrancar.</summary>
public sealed class AppState(DiagnosisSession session, ProfileManager profile, TelemetryService telemetry)
{
    public AppStateResponse Current() =>
        new(AppInfo.Version, session.Snapshot, profile.Status, telemetry.Selection);
}
