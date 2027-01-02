using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Settings;

/// <summary>Una comprobación del hito 2, con la lectura que la respalda o lo que falta para poder declararla.</summary>
/// <param name="Declared">La lectura con la que se declaró, o null si no lo está.</param>
/// <param name="Evidence">La que hay ahora; sin ella no se puede declarar.</param>
public sealed record CarCheck(string Id, string Text, Evidence? Declared, Evidence? Evidence, string? Missing);

/// <summary>Un valor del que dependen las escrituras y si se ha contrastado en este coche.</summary>
public sealed record InterlockValue(string Name, string Label, DateTimeOffset? ValidatedAt);

/// <param name="Vehicle">El coche del que se habla, con el bastidor oculto; null si no se ha leído ninguno.</param>
/// <param name="Checks">Vacía en los demás coches: allí solo se contrastan los valores en vivo.</param>
/// <param name="FirstClear">El primer borrado comprobado de este coche (hito 3).</param>
/// <param name="Simulated">Con el simulador no hace falta declarar nada: no hay coche.</param>
public sealed record MilestonesResponse(
    string? Vehicle, DateTimeOffset? Hito2At, bool Hito2Passed, IReadOnlyList<CarCheck> Checks,
    IReadOnlyList<InterlockValue> Values, FirstClear? FirstClear, bool Charger, bool Simulated);

public sealed record FirstClear(DateTimeOffset At, string Module);

public sealed record Hito2Request(bool IntervalsMatch, bool LampTestMatch, bool ScanMatches, bool EngineCodesMatch);

/// <summary>Lo comprobado en el coche conectado o, si no lo hay, en el último leído.</summary>
public sealed class MilestoneViews(
    Milestones milestones, CarChecks checks, ScanStore store, DiagnosisSession session, CatalogService catalog,
    ServiceOptions options, LogStore log, TimeProvider time)
{
    private const string NoCar = "Falta escanear el coche y leer su bastidor.";

    public MilestonesResponse State()
    {
        var car = Car();
        var declared = milestones.Hito2(car?.Vin);
        CarCheck Check(string id, string text, Evidence? before, Func<long, CheckEvidence> find)
        {
            var found = car is null ? new CheckEvidence(null, NoCar) : find(car.Id);
            return new CarCheck(id, text, before, found.Evidence, found.Missing);
        }

        var first = milestones.Hito3(car?.Vin);
        return new MilestonesResponse(
            car is null ? null : Vin.Mask(car.Vin!),
            declared?.At,
            declared?.Passed == true,
            !Declarable ? [] :
            [
                Check("intervalsMatch", "Los intervalos de servicio coinciden con los del cuadro.", declared?.Intervals,
                    checks.Intervals),
                Check("lampTestMatch",
                    "Al quitar una bombilla de la matrícula, el FRM la señala, y al ponerla deja de estar presente.",
                    declared?.LampTest, checks.LampTest),
                Check("scanMatches",
                    "El escaneo coincide con otra herramienta (Deep OBD o ISTA) en módulos, códigos y estado.",
                    declared?.Scan, checks.Scan),
                Check("engineCodesMatch",
                    "Los códigos P de la DDE coinciden con los de esa herramienta (se mostrarán).", declared?.EngineCodes,
                    checks.EngineCodes),
            ],
            Values(car),
            first is null ? null : new FirstClear(first.At, CarModel.E90.Module((byte)first.Address).ShortName),
            milestones.ChargerAvailable,
            options.Simulate);
    }

    /// <summary>
    /// De esas comprobaciones dependen los códigos P de la DDE y el borrado, que solo existen en la serie E: en los demás coches solo se
    /// contrastan los valores en vivo.
    /// </summary>
    private bool Declarable => session.Model.Protocol == DiagnosticProtocol.Kwp;

    /// <returns>Null, o por qué no se puede declarar.</returns>
    public string? Declare(Hito2Request request)
    {
        if (!Declarable)
        {
            return "En este coche no hay nada que declarar: basta con contrastar los valores en vivo.";
        }

        if (Car() is not { } car)
        {
            return NoCar;
        }

        var problems = new List<string>();
        Evidence? Take(bool wanted, Func<long, CheckEvidence> find)
        {
            if (!wanted)
            {
                return null;
            }

            var found = find(car.Id);
            if (found.Missing is not null)
            {
                problems.Add(found.Missing);
            }

            return found.Evidence;
        }

        var milestone = new Milestone2(time.GetUtcNow(), car.Vin,
            Take(request.IntervalsMatch, checks.Intervals), Take(request.LampTestMatch, checks.LampTest),
            Take(request.ScanMatches, checks.Scan), Take(request.EngineCodesMatch, checks.EngineCodes));
        if (problems.Count > 0)
        {
            return string.Join(" ", problems);
        }

        milestones.Declare(milestone);
        log.Audit("hito 2 declarado", new
        {
            intervalos = milestone.Intervals?.ScanId,
            bombilla = milestone.LampTest?.ScanId,
            escaneo = milestone.Scan?.ScanId,
            codigosP = milestone.EngineCodes?.ScanId,
            superado = milestone.Passed,
        });
        return null;
    }

    /// <summary>El coche conectado o el último leído; sin bastidor no hay a quién apuntar nada.</summary>
    private VehicleRecord? Car() => (session.Vehicle ?? store.CurrentVehicle()) is { Vin: not null } car ? car : null;

    private IReadOnlyList<InterlockValue> Values(VehicleRecord? car)
    {
        if (session.Engine is not { IsImmature: false } engine)
        {
            return [];
        }

        var validated = catalog.Validated(car?.Vin, engine.Sgbd);
        var model = session.Model;
        string[] names = [model.VoltageParameter, model.SpeedParameter, model.EngineSpeedParameter];
        return [.. names.Where(p => engine.Parameter(p) is not null).Select(p => new InterlockValue(
            p, CatalogService.Label(engine, engine.Parameter(p)!), validated.TryGetValue(p, out var at) ? at : null))];
    }
}
