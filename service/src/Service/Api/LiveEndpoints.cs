using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Api;

/// <summary>Vista en vivo: catálogo, paneles, límites y grabaciones (fase 3).</summary>
public static class LiveEndpoints
{
    private const int DefaultPoints = 3000;
    private const int MaximumPoints = 20_000;

    public static void MapLiveApi(this WebApplication app, RouteGroupBuilder api, RouteGroupBuilder control)
    {
        api.MapGet("/parameters", (CatalogService catalog) => TypedResults.Ok(catalog.Catalog()));

        control.MapPut("/parameters/{name}/validation", Results<NoContent, NotFound, Conflict<ErrorResponse>> (
            string name, ValidationRequest request, CatalogService catalog) =>
            !catalog.Exists(name) ? TypedResults.NotFound()
            : catalog.Validate(name, request.Validated) is { } problem
                ? TypedResults.Conflict(new ErrorResponse(problem))
                : TypedResults.NoContent());

        api.MapGet("/panels", (PanelStore panels, DiagnosisSession session) => TypedResults.Ok(panels.Get().For(session.Engine)));

        control.MapPut("/panels", Results<Ok<PanelSet>, BadRequest<ErrorResponse>> (
            PanelsRequest request, PanelStore panels) =>
            panels.Save(request.Panels) is { } problem
                ? TypedResults.BadRequest(new ErrorResponse(problem))
                : TypedResults.Ok(panels.Get()));

        control.MapPost("/panels/restore", (PanelStore panels, DiagnosisSession session) =>
            TypedResults.Ok(panels.Restore().For(session.Engine)));

        api.MapGet("/thresholds", (ThresholdStore thresholds) => TypedResults.Ok(thresholds.List()));

        control.MapPut("/thresholds", Results<Ok<IReadOnlyList<Threshold>>, BadRequest<ErrorResponse>> (
            ThresholdsRequest request, ThresholdStore thresholds, ThresholdMonitor monitor, LogStore log) =>
        {
            if (thresholds.Replace(request.Thresholds) is { } problem)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem));
            }

            monitor.Reload();
            log.Audit("límites propios", new { cuantos = request.Thresholds.Count });
            return TypedResults.Ok(thresholds.List());
        });

        api.MapGet("/recordings", (RecordingStore recordings) => TypedResults.Ok(recordings.List()));

        control.MapPost("/recordings", Results<Ok<RecordingStatus>, Conflict<ErrorResponse>> (
            RecordingRequest? request, RecordingService recording) =>
        {
            var (status, problem) = recording.Start(request?.Name, request?.Parameters);
            return status is not null
                ? TypedResults.Ok(status)
                : TypedResults.Conflict(new ErrorResponse(problem!));
        });

        control.MapPost("/recordings/current/stop", Results<NoContent, NotFound> (RecordingService recording) =>
            recording.Stop() ? TypedResults.NoContent() : TypedResults.NotFound());

        control.MapPost("/recordings/current/markers", Results<NoContent, NotFound> (
            MarkerRequest? request, RecordingService recording) =>
            recording.Mark(request?.Label) ? TypedResults.NoContent() : TypedResults.NotFound());

        api.MapGet("/recordings/{id:long}", Results<Ok<RecordingDetail>, NotFound> (long id, RecordingStore recordings) =>
            recordings.Get(id) is { } recording ? TypedResults.Ok(recording) : TypedResults.NotFound());

        api.MapGet("/recordings/{id:long}/data", Results<Ok<RecordingData>, NotFound> (
            long id, long? fromMs, long? toMs, int? points, RecordingStore recordings) =>
        {
            if (recordings.Get(id) is not { } recording)
            {
                return TypedResults.NotFound();
            }

            var samples = recordings.Samples(id, fromMs ?? 0, toMs ?? long.MaxValue);
            return TypedResults.Ok(Downsampler.Reduce(
                samples, recording.Channels.Count, Math.Clamp(points ?? DefaultPoints, 100, MaximumPoints)));
        });

        api.MapGet("/recordings/{id:long}/csv", Results<FileContentHttpResult, NotFound> (
            long id, RecordingStore recordings, CarSelection cars, Database database) =>
        {
            if (recordings.Get(id) is not { } recording)
            {
                return TypedResults.NotFound();
            }

            var csv = RecordingCsv.Write(cars.Current, recording, recordings.Samples(id, 0, long.MaxValue), database.Origin);
            // Con marca de orden de bytes para que las hojas de cálculo reconozcan los acentos.
            return TypedResults.File(
                [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv)], "text/csv; charset=utf-8",
                database.Origin.FileName($"grabacion-{cars.Current.Id}-{recording.Summary.StartedAt.ToLocalTime():yyyyMMdd-HHmm}.csv"));
        });

        control.MapDelete("/recordings/{id:long}", Results<NoContent, NotFound, Conflict<ErrorResponse>> (
            long id, RecordingStore recordings, RecordingService recording, LogStore log) =>
        {
            if (recording.Current?.Id == id)
            {
                return TypedResults.Conflict(new ErrorResponse("Detén la grabación antes de borrarla."));
            }

            if (!recordings.Delete(id))
            {
                return TypedResults.NotFound();
            }

            log.Audit("grabación borrada", new { grabacion = id });
            return TypedResults.NoContent();
        });
    }
}
