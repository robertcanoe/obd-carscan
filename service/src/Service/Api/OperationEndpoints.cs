using System.Globalization;
using Microsoft.AspNetCore.Http.HttpResults;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Settings;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Api;

public static class OperationEndpoints
{
    public static void MapOperationApi(RouteGroupBuilder api, RouteGroupBuilder control)
    {
        api.MapGet("/operations/{address}",
            Results<Ok<IReadOnlyList<OperationAvailability>>, BadRequest<ErrorResponse>> (
                string address, OperationService operations) =>
            Address(address) is { } value
                ? TypedResults.Ok(operations.Available(value))
                : TypedResults.BadRequest(new ErrorResponse("Dirección de módulo no válida.")));

        control.MapPost("/operations/prepare",
            async Task<Results<Ok<PreparedOperation>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>>> (
                PrepareRequest request, OperationService operations) =>
            {
                if (Address(request.Module) is not { } address)
                {
                    return TypedResults.BadRequest(new ErrorResponse("Dirección de módulo no válida."));
                }

                try
                {
                    return TypedResults.Ok(await operations.Prepare(request.Operation, address));
                }
                catch (OperationRefusedException e)
                {
                    return TypedResults.Conflict(new ErrorResponse(e.Message));
                }
            });

        control.MapPost("/operations/execute",
            async Task<Results<Ok<OperationResult>, BadRequest<ErrorResponse>, Conflict<ErrorResponse>>> (
                ExecuteRequest request, OperationService operations) =>
            {
                try
                {
                    return TypedResults.Ok(await operations.Execute(request));
                }
                catch (OperationInputException e)
                {
                    return TypedResults.BadRequest(new ErrorResponse(e.Message));
                }
                catch (OperationRefusedException e)
                {
                    return TypedResults.Conflict(new ErrorResponse(e.Message));
                }
            });

        control.MapDelete("/operations/current", (OperationService operations) =>
        {
            operations.Cancel();
            return TypedResults.NoContent();
        });

        api.MapGet("/operations/{address}/last", Results<Ok<LastOperation>, NoContent, BadRequest<ErrorResponse>> (
            string address, OperationService operations) =>
            Address(address) is not { } value
                ? TypedResults.BadRequest(new ErrorResponse("Dirección de módulo no válida."))
                : operations.Last(value) is { } last ? TypedResults.Ok(last) : TypedResults.NoContent());

        api.MapGet("/milestones", (MilestoneViews milestones) => TypedResults.Ok(milestones.State()));

        control.MapPut("/milestones/hito2", Results<Ok<MilestonesResponse>, Conflict<ErrorResponse>> (
            Hito2Request request, MilestoneViews milestones) =>
            milestones.Declare(request) is { } problem
                ? TypedResults.Conflict(new ErrorResponse(problem))
                : TypedResults.Ok(milestones.State()));

        control.MapPut("/milestones/charger", (
            ChargerRequest request, Milestones milestones, MilestoneViews views, LogStore log, TimeProvider time) =>
        {
            milestones.Declare(new ChargerDeclaration(time.GetUtcNow(), request.Available));
            log.Audit("cargador declarado", new { disponible = request.Available });
            return TypedResults.Ok(views.State());
        });

        api.MapGet("/simulator", Results<Ok<SimulatorState>, NotFound> (ICableFactory cable, ServiceOptions options) =>
            Simulator(cable, options) is { } car
                ? TypedResults.Ok(new SimulatorState(car.EngineRunning, car.ChargerConnected))
                : TypedResults.NotFound());

        control.MapPut("/simulator", Results<Ok<SimulatorState>, NotFound> (
            SimulatorChange request, ICableFactory cable, ServiceOptions options) =>
        {
            if (Simulator(cable, options) is not { } car)
            {
                return TypedResults.NotFound();
            }

            car.EngineRunning = request.EngineRunning ?? car.EngineRunning;
            car.ChargerConnected = request.ChargerConnected ?? car.ChargerConnected;
            return TypedResults.Ok(new SimulatorState(car.EngineRunning, car.ChargerConnected));
        });
    }

    private static CableSimulator.SimulatedCar? Simulator(ICableFactory cable, ServiceOptions options) =>
        options.Simulate && cable is SimulatorCableFactory simulator ? simulator.Cable.Car : null;

    private static byte? Address(string? text) =>
        byte.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address) ? address : null;
}

public sealed record ChargerRequest(bool Available);

/// <param name="ChargerConnected">Con el motor parado, los 13 V de una escritura solo salen de un cargador.</param>
public sealed record SimulatorState(bool EngineRunning, bool ChargerConnected);

/// <summary>Lo que se cambia en el coche simulado; lo que no se dice se queda como está.</summary>
public sealed record SimulatorChange(bool? EngineRunning = null, bool? ChargerConnected = null);
