using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Cable;
using ObdCarScan.Service.Connection;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Reports;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Scans;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Telemetry;
using ObdCarScan.Service.Vehicle;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Api;

public static class ApiEndpoints
{
    private const string BmwFolderKey = "bmwFolder";
    private const int ExportLimit = 20_000;
    private const int MaximumNote = 300;

    public static void MapApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        var control = app.MapGroup("/api").AddEndpointFilter<ControllerOnly>();

        api.MapGet("/session", (AppState state) => TypedResults.Ok(state.Current()));

        control.MapPost("/shutdown", (
            HttpContext context, ClientHub hub, IHostApplicationLifetime lifetime, LogStore log) =>
        {
            log.Audit("cierre pedido desde la interfaz", new { });
            hub.Publish("closing", new { });
            context.Response.OnCompleted(async () =>
            {
                // El aviso tiene que llegar a las ventanas antes de cortarlas.
                await Task.Delay(200);
                lifetime.StopApplication();
            });
            return TypedResults.Accepted((string?)null);
        });

        control.MapPost("/session/connect", async Task<Results<Ok<SessionSnapshot>, Conflict<ErrorResponse>>> (
            ConnectRequest request, DiagnosisWorker worker, DiagnosisSession session, ICableFactory cables) =>
        {
            string port;
            try
            {
                port = cables.Choose(session.Model, request.Port, session.Snapshot.Port);
            }
            catch (NoCableException e)
            {
                return TypedResults.Conflict(new ErrorResponse(e.Message));
            }

            return TypedResults.Ok(await worker.Run("connect", JobPriority.Read, () =>
            {
                session.Connect(port);
                return session.Snapshot;
            }));
        });

        control.MapPost("/session/disconnect", async (
            DiagnosisWorker worker, DiagnosisSession session, ScanService scans, TelemetryService telemetry,
            RecordingService recordings, OperationService operations, CableCheckService checks) =>
        {
            operations.Cancel();
            scans.Cancel();
            checks.Cancel();
            recordings.Stop("Has desconectado el cable.");
            telemetry.Unsubscribe();
            return TypedResults.Ok(await worker.Run("disconnect", JobPriority.Stop, () =>
            {
                session.Disconnect();
                return session.Snapshot;
            }));
        });

        control.MapPut("/car", async Task<Results<Ok<CarView>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>>> (
            CarRequest request, CarSelection cars, DiagnosisWorker worker, DiagnosisSession session, ScanService scans,
            OperationService operations, CableCheckService checks, RecordingService recordings, TelemetryService telemetry) =>
        {
            if (CarModel.Find(request.Id) is not { } model)
            {
                return TypedResults.BadRequest(new ErrorResponse("No se conoce ese coche."));
            }

            if (model != cars.Current)
            {
                if (scans.Running || operations.Busy || checks.Running)
                {
                    return TypedResults.Conflict(new ErrorResponse("Espera a que termine lo que está en curso."));
                }

                if (recordings.Current is not null)
                {
                    return TypedResults.Conflict(new ErrorResponse("Detén antes la grabación."));
                }

                telemetry.Unsubscribe();
                await worker.Run("change-car", JobPriority.Read, () =>
                {
                    session.ChangeCar(model);
                    return true;
                });
            }

            return TypedResults.Ok(CarView.From(cars.Current));
        });

        api.MapGet("/ports", (IPortScanner ports) => TypedResults.Ok(ports.Scan()));

        control.MapPost("/cable-checks", Results<Accepted<JobStarted>, Conflict<ErrorResponse>> (
            CableCheckService checks, ScanService scans, OperationService operations, DiagnosisSession session) =>
            (session.Snapshot, scans.Running || operations.Busy) switch
            {
                (_, true) => TypedResults.Conflict(new ErrorResponse("Espera a que termine lo que está en curso.")),
                ({ Port: null }, _) => TypedResults.Conflict(new ErrorResponse("Conecta antes el cable.")),
                ({ Moving: true }, _) =>
                    TypedResults.Conflict(new ErrorResponse("El coche se está moviendo: la comprobación se hace parado.")),
                _ => TypedResults.Accepted("/api/cable-checks", new JobStarted(checks.Start())),
            });

        control.MapDelete("/cable-checks/current", Results<NoContent, NotFound> (CableCheckService checks) =>
            checks.Cancel() ? TypedResults.NoContent() : TypedResults.NotFound());

        api.MapGet("/cable-checks", (CableCheckStore store) => TypedResults.Ok(store.Recent()));

        api.MapGet("/connection/repeated", (ConnectionEvidence evidence) => TypedResults.Ok(evidence.Repeated()));

        api.MapGet("/connection/report", (ConnectionEvidence evidence, Database database, TimeProvider time, LogStore log) =>
        {
            var html = evidence.Report();
            log.Audit("informe de conexión", new { });
            return TypedResults.File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8",
                database.Origin.FileName($"informe-conexion-{time.GetLocalNow():yyyyMMdd-HHmm}.html"));
        });

        api.MapGet("/profile", (ProfileManager profile) => TypedResults.Ok(profile.Status));

        control.MapPost("/profile/generate", Results<Accepted, Conflict<ErrorResponse>> (
            ProfileManager profile, IHostApplicationLifetime lifetime) =>
            profile.StartGeneration(cancellationToken: lifetime.ApplicationStopping)
                ? TypedResults.Accepted("/api/profile")
                : TypedResults.Conflict(new ErrorResponse("Ya se está generando.")));

        api.MapGet("/settings", (SettingsStore settings, DiagnosisSession session) =>
            TypedResults.Ok(Settings(settings, session)));

        control.MapPut("/settings", Results<Ok<SettingsResponse>, BadRequest<ErrorResponse>> (
            SettingsRequest request, SettingsStore settings, DiagnosisSession session, LogStore log) =>
        {
            if (!string.IsNullOrWhiteSpace(request.BmwFolder) && !Directory.Exists(request.BmwFolder))
            {
                return TypedResults.BadRequest(new ErrorResponse("Esa carpeta no existe."));
            }

            settings.Set(BmwFolderKey, string.IsNullOrWhiteSpace(request.BmwFolder) ? null : request.BmwFolder);
            log.Audit("ajustes", new { carpetaBmw = !string.IsNullOrWhiteSpace(request.BmwFolder) });
            return TypedResults.Ok(Settings(settings, session));
        });

        control.MapPost("/scans", Results<Accepted<JobStarted>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>> (
            ScanService scans, DiagnosisSession session, OperationService operations, CableCheckService checks,
            ScanRequest? request) =>
        {
            if (operations.Busy || checks.Running)
            {
                return TypedResults.Conflict(new ErrorResponse("Espera a que termine lo que está en curso."));
            }

            if (session.Snapshot.Moving)
            {
                return TypedResults.Conflict(new ErrorResponse("El coche se está moviendo: el escaneo se hace parado."));
            }

            byte[]? only = null;
            if (request?.Modules is { } modules)
            {
                var parsed = modules.Select(ParseAddress).ToList();
                if (parsed.Count == 0 || parsed.Contains(null))
                {
                    return TypedResults.BadRequest(new ErrorResponse("Dirección de módulo no válida."));
                }

                only = [.. parsed.Select(a => a!.Value)];
            }

            return TypedResults.Accepted("/api/scans", new JobStarted(
                scans.Start(only, request?.StoppedConfirmed ?? false)));
        });

        control.MapDelete("/scans/current", Results<NoContent, NotFound> (ScanService scans) =>
            scans.Cancel() ? TypedResults.NoContent() : TypedResults.NotFound());

        api.MapGet("/scans", (ScanStore store) => TypedResults.Ok(store.List()));

        api.MapGet("/scans/{id:long}", Results<Ok<ScanView>, NotFound> (long id, DiagnosisViews views) =>
            views.Scan(id) is { } scan ? TypedResults.Ok(scan) : TypedResults.NotFound());

        api.MapGet("/scans/{from:long}/diff/{to:long}", Results<Ok<DiffView>, NotFound> (
            long from, long to, DiagnosisViews views) =>
            views.Diff(from, to) is { } diff ? TypedResults.Ok(diff) : TypedResults.NotFound());

        api.MapGet("/scans/{from:long}/diff/{to:long}/report", Results<FileContentHttpResult, NotFound> (
            long from, long to, DiagnosisViews views, Database database, TimeProvider time, LogStore log) =>
        {
            if (views.Scan(from) is not { } before || views.Scan(to) is not { } after || views.Diff(from, to) is not { } diff)
            {
                return TypedResults.NotFound();
            }

            log.Audit("informe de comparación", new { antes = from, despues = to });
            var html = ComparisonReport.Write(before, after, diff, time.GetLocalNow(), database.Origin);
            return TypedResults.File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", database.Origin.FileName(
                $"comparacion-{after.Car.Id}-{before.StartedAt.ToLocalTime():yyyyMMdd-HHmm}-{after.StartedAt.ToLocalTime():yyyyMMdd-HHmm}.html"));
        });

        api.MapGet("/scans/{id:long}/csv", Results<FileContentHttpResult, NotFound> (
            long id, DiagnosisViews views, Database database, LogStore log) =>
        {
            if (views.Scan(id) is not { } scan)
            {
                return TypedResults.NotFound();
            }

            log.Audit("averías en CSV", new { escaneo = id });
            // Con la marca de orden de bytes, las hojas de cálculo reconocen los acentos.
            return TypedResults.File([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(ScanCsv.Write(scan, database.Origin))],
                "text/csv; charset=utf-8", database.Origin.FileName($"averias-{scan.Car.Id}-{scan.StartedAt.ToLocalTime():yyyyMMdd-HHmm}.csv"));
        });

        control.MapPut("/scans/{id:long}/note", Results<NoContent, NotFound, BadRequest<ErrorResponse>> (
            long id, NoteRequest request, ScanStore store) =>
        {
            var note = request.Note?.Trim();
            return note?.Length > MaximumNote
                ? TypedResults.BadRequest(new ErrorResponse($"La nota no puede tener más de {MaximumNote} letras."))
                : store.SetNote(id, string.IsNullOrEmpty(note) ? null : note) ? TypedResults.NoContent() : TypedResults.NotFound();
        });

        api.MapGet("/scans/{id:long}/report", Results<FileContentHttpResult, NotFound> (
            long id, bool? vin, DiagnosisViews views, ScanStore store, Database database, TimeProvider time,
            LogStore log) =>
        {
            if (views.Scan(id) is not { } scan)
            {
                return TypedResults.NotFound();
            }

            // El bastidor solo se incluye si se pide expresamente (T-209), y es el del coche de ese escaneo.
            var number = vin == true ? store.Vehicle(scan.VehicleId)?.Vin : null;
            log.Audit("informe", new { escaneo = id, conBastidor = number is not null });
            var html = HtmlReport.Write(scan, number, time.GetLocalNow(), database.Origin);
            return TypedResults.File(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8",
                database.Origin.FileName($"informe-{scan.Car.Id}-{scan.StartedAt.ToLocalTime():yyyyMMdd-HHmm}.html"));
        });

        api.MapGet("/modules", (DiagnosisViews views) => TypedResults.Ok(views.Inventory()));

        api.MapGet("/modules/{address}", Results<Ok<ModuleDetailView>, NotFound> (string address, DiagnosisViews views) =>
            ParseAddress(address) is { } value && views.Module(value) is { } module
                ? TypedResults.Ok(module)
                : TypedResults.NotFound());

        api.MapGet("/faults", (DiagnosisViews views) => TypedResults.Ok(views.Faults()));

        api.MapGet("/rules/severity", () => TypedResults.Ok(SeverityRule.Explanation));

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

        app.MapLiveApi(api, control);
        VehicleEndpoints.MapVehicleApi(api, control);
        OperationEndpoints.MapOperationApi(api, control);
        BackupEndpoints.MapBackupApi(api, control);

        api.MapGet("/audit", (LogStore log, int? limit) =>
            TypedResults.Ok(log.RecentAudit(Math.Clamp(limit ?? 200, 1, 1000))));

        api.MapGet("/audit/export", (LogStore log, ScanStore store, Database database, TimeProvider time) =>
        {
            var vins = store.Vins();
            var telegrams = log.Telegrams(ExportLimit).Reverse().Select(t => new ExportedTelegram(t.At, t.Car, t.JobId,
                t.JobKind, t.Address.ToString("X2"), t.Addressing, t.Request,
                Redaction.Response(t.Request, t.Response, vins), t.Status, t.Nrc, t.DurationMs, t.Error, t.Resent)).ToList();
            var totals = log.Totals();
            var omitted = Math.Max(0, totals.Audit - ExportLimit) + Math.Max(0, totals.Telegrams - ExportLimit);
            return TypedResults.Ok(new AuditExport(time.GetUtcNow(), AppInfo.Version, database.Origin, omitted,
                log.RecentAudit(ExportLimit).Reverse().ToList(), telegrams));
        });
    }

    private static byte? ParseAddress(string text) =>
        byte.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address) ? address : null;

    private static SettingsResponse Settings(SettingsStore settings, DiagnosisSession session)
    {
        var folder = settings.Get<string>(BmwFolderKey);
        var sgbds = session.KnownModules.Select(session.SgbdAt).OfType<string>().ToList();
        return new SettingsResponse(folder, BmwFiles.Missing(folder, session.Model, sgbds));
    }
}

/// <summary>El estado que la interfaz necesita al arrancar.</summary>
public sealed class AppState(
    DiagnosisSession session, ProfileManager profile, TelemetryService telemetry, RecordingService recordings, WriteLock writes,
    CarSelection cars)
{
    public AppStateResponse Current() =>
        new(AppInfo.Version, !writes.IsOpen, CarView.From(cars.Current), CarView.All, session.Snapshot, profile.Status, telemetry.Selection, recordings.Current);
}
