using System.Text;
using Microsoft.AspNetCore.Http.HttpResults;
using ObdCarScan.Service.Maintenance;
using ObdCarScan.Service.Reports;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Api;

/// <summary>Vehículo y mantenimiento (fase 4).</summary>
public static class VehicleEndpoints
{
    public static void MapVehicleApi(RouteGroupBuilder api, RouteGroupBuilder control)
    {
        api.MapGet("/vehicle", (VehicleViews views) => TypedResults.Ok(views.Card()));

        api.MapGet("/vehicle/vin", Results<Ok<VinResponse>, NotFound> (VehicleViews views) =>
            views.FullVin() is { } vin ? TypedResults.Ok(new VinResponse(vin)) : TypedResults.NotFound());

        api.MapGet("/service", (VehicleViews views) => TypedResults.Ok(views.Service()));

        api.MapGet("/filter", (VehicleViews views) => TypedResults.Ok(views.Filter()));

        api.MapGet("/maintenance", (MaintenanceStore book) => TypedResults.Ok(book.View()));

        control.MapPost("/maintenance/entries", Results<Ok<MaintenanceEntry>, BadRequest<ErrorResponse>> (
            EntryInput input, MaintenanceStore book, LogStore log) =>
        {
            var (entry, problem) = book.Add(input);
            if (entry is null)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem!));
            }

            log.Audit("libro: entrada añadida", new { titulo = entry.Title, fecha = entry.Date });
            return TypedResults.Ok(entry);
        });

        control.MapPut("/maintenance/entries/{id:long}", Results<NoContent, NotFound, BadRequest<ErrorResponse>> (
            long id, EntryInput input, MaintenanceStore book, LogStore log) =>
        {
            var (found, problem) = book.Update(id, input);
            if (problem is not null)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem));
            }

            if (!found)
            {
                return TypedResults.NotFound();
            }

            log.Audit("libro: entrada modificada", new { id, titulo = input.Title });
            return TypedResults.NoContent();
        });

        control.MapDelete("/maintenance/entries/{id:long}", Results<NoContent, NotFound> (
            long id, MaintenanceStore book, LogStore log) =>
        {
            if (!book.Delete(id))
            {
                return TypedResults.NotFound();
            }

            log.Audit("libro: entrada borrada", new { id });
            return TypedResults.NoContent();
        });

        control.MapPost("/maintenance/reminders", Results<Ok<Reminder>, BadRequest<ErrorResponse>> (
            ReminderInput input, MaintenanceStore book, LogStore log) =>
        {
            var (reminder, problem) = book.AddReminder(input);
            if (reminder is null)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem!));
            }

            log.Audit("libro: recordatorio añadido", new { titulo = reminder.Title });
            return TypedResults.Ok(reminder);
        });

        control.MapPut("/maintenance/reminders/{id:long}", Results<NoContent, NotFound, BadRequest<ErrorResponse>> (
            long id, ReminderInput input, MaintenanceStore book, LogStore log) =>
        {
            var (found, problem) = book.UpdateReminder(id, input);
            if (problem is not null)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem));
            }

            if (!found)
            {
                return TypedResults.NotFound();
            }

            log.Audit("libro: recordatorio modificado", new { id, titulo = input.Title });
            return TypedResults.NoContent();
        });

        control.MapDelete("/maintenance/reminders/{id:long}", Results<NoContent, NotFound> (
            long id, MaintenanceStore book, LogStore log) =>
        {
            if (!book.DeleteReminder(id))
            {
                return TypedResults.NotFound();
            }

            log.Audit("libro: recordatorio borrado", new { id });
            return TypedResults.NoContent();
        });

        control.MapPost("/maintenance/reminders/{id:long}/done", Results<NoContent, NotFound, BadRequest<ErrorResponse>> (
            long id, ReminderDoneRequest request, MaintenanceStore book, LogStore log) =>
        {
            var (found, problem) = book.Done(id, request.Date, request.Km, request.AddEntry);
            if (problem is not null)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem));
            }

            if (!found)
            {
                return TypedResults.NotFound();
            }

            log.Audit("libro: recordatorio hecho", new { id, fecha = request.Date });
            return TypedResults.NoContent();
        });

        api.MapGet("/maintenance/export", (MaintenanceStore book) => TypedResults.Ok(book.Export()));

        api.MapGet("/maintenance/report", (MaintenanceStore book, CarSelection cars, Database database, TimeProvider time) =>
            TypedResults.File(
                Encoding.UTF8.GetBytes(MaintenanceReport.Write(book.View(), cars.Current, time.GetLocalNow(), database.Origin)),
                "text/html; charset=utf-8",
                database.Origin.FileName($"libro-{cars.Current.Id}-{time.GetLocalNow():yyyyMMdd}.html")));

        control.MapPost("/maintenance/import", Results<Ok<ImportResult>, BadRequest<ErrorResponse>> (
            MaintenanceExport data, MaintenanceStore book, LogStore log) =>
        {
            var (result, problem) = book.Import(data);
            if (result is null)
            {
                return TypedResults.BadRequest(new ErrorResponse(problem!));
            }

            log.Audit("libro: copia importada", new { entradas = result.Entries, recordatorios = result.Reminders });
            return TypedResults.Ok(result);
        });
    }
}
