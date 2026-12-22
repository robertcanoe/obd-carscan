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

        api.MapGet("/milestones", (Milestones milestones, ServiceOptions options) =>
            TypedResults.Ok(State(milestones, options)));

        control.MapPut("/milestones/hito2", (
            Hito2Request request, Milestones milestones, ServiceOptions options, LogStore log, TimeProvider time) =>
        {
            var milestone = new Milestone2(time.GetUtcNow(), request.IntervalsMatch, request.LampTestMatch,
                request.ScanMatches, request.EngineCodesMatch);
            milestones.Declare(milestone);
            log.Audit("hito 2 declarado", new
            {
                intervalos = request.IntervalsMatch,
                bombilla = request.LampTestMatch,
                escaneo = request.ScanMatches,
                codigosP = request.EngineCodesMatch,
                superado = milestone.Passed,
            });
            return TypedResults.Ok(State(milestones, options));
        });

        control.MapPut("/milestones/charger", (
            ChargerRequest request, Milestones milestones, ServiceOptions options, LogStore log, TimeProvider time) =>
        {
            milestones.Declare(new ChargerDeclaration(time.GetUtcNow(), request.Available));
            log.Audit("cargador declarado", new { disponible = request.Available });
            return TypedResults.Ok(State(milestones, options));
        });

        api.MapGet("/simulator", Results<Ok<SimulatorState>, NotFound> (ICableFactory cable, ServiceOptions options) =>
            Simulator(cable, options) is { } car
                ? TypedResults.Ok(new SimulatorState(car.EngineRunning))
                : TypedResults.NotFound());

        control.MapPut("/simulator", Results<Ok<SimulatorState>, NotFound> (
            SimulatorState request, ICableFactory cable, ServiceOptions options) =>
        {
            if (Simulator(cable, options) is not { } car)
            {
                return TypedResults.NotFound();
            }

            car.EngineRunning = request.EngineRunning;
            return TypedResults.Ok(request);
        });
    }

    private static MilestonesResponse State(Milestones milestones, ServiceOptions options) =>
        new(milestones.Hito2, milestones.Hito2Passed, milestones.ChargerAvailable, options.Simulate);

    private static CableSimulator.SimulatedCar? Simulator(ICableFactory cable, ServiceOptions options) =>
        options.Simulate && cable is SimulatorCableFactory simulator ? simulator.Cable.Car : null;

    private static byte? Address(string? text) =>
        byte.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address) ? address : null;
}

/// <param name="Simulated">Con el simulador no hace falta declarar nada: no hay coche.</param>
public sealed record MilestonesResponse(Milestone2? Hito2, bool Hito2Passed, bool Charger, bool Simulated);

public sealed record Hito2Request(bool IntervalsMatch, bool LampTestMatch, bool ScanMatches, bool EngineCodesMatch);

public sealed record ChargerRequest(bool Available);

public sealed record SimulatorState(bool EngineRunning);
