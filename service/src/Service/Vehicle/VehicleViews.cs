using System.Globalization;
using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Vehicle;

/// <summary>La ficha del vehículo (F-40). El bastidor va oculto; el completo solo se pide aparte.</summary>
public sealed record VehicleCard(
    string? VinMasked, int? OdometerKm, DateTimeOffset? OdometerAt, string? EngineSgbd, string? EnginePartNumber,
    DateOnly? EngineProductionDate, DateTimeOffset? LastScanAt, int Modules);

public sealed record ServiceItem(
    byte Address, string Module, byte Kind, string Label, string? Short, IntervalUnit Unit, int Remaining,
    int PercentAvailable, int ResetCount, int TotalThousandKm, int? DueMonth, int? DueYear, DateTimeOffset ReadAt);

/// <param name="Problem">Por qué faltan sus intervalos, o null.</param>
public sealed record ServiceSource(byte Address, string Module, DateTimeOffset? ReadAt, string? Problem);

/// <summary>Los intervalos que guardan las centralitas, juntos (F-41).</summary>
/// <param name="Unsupported">Por qué no se leen en este coche, o null si se leen.</param>
public sealed record ServiceView(
    IReadOnlyList<ServiceItem> Items, IReadOnlyList<ServiceSource> Sources, string? Unsupported = null);

public sealed record FilterValue(string Name, string Label, double Value, string? Unit, int Digits, bool Validated);

/// <summary>El filtro de partículas según la última lectura (F-45).</summary>
/// <param name="LastRegenerationsKm">Kilometraje de las últimas regeneraciones, de la más reciente a la más antigua.</param>
/// <param name="Request">Valor de la solicitud de regeneración: según la base de datos, 0 no y 1 sí.</param>
/// <param name="Block">Valor del bloqueo de la regeneración: según la base de datos, 0 no y 1 sí.</param>
/// <param name="StatusRegister">Registro de estado, en bruto: la base de datos no dice qué significa cada bit.</param>
/// <param name="Missing">Si no hay ningún valor, por qué; null si los hay.</param>
public sealed record FilterView(
    DateTimeOffset? ReadAt, string? Sgbd, string? Problem, IReadOnlyList<FilterValue> Values,
    IReadOnlyList<int> LastRegenerationsKm, int? Request, int? Block, string? StatusRegister, string? Missing = null);

/// <summary>Lo que se sabe del vehículo por los escaneos guardados.</summary>
public sealed class VehicleViews(ScanStore store, ProfileManager profile, CatalogService catalog, CarSelection cars)
{
    private const string UnknownIntervals =
        "La aplicación no lee los intervalos de servicio de este coche: BMW cambió su formato en la serie F y no hay con qué " +
        "comprobar cómo se interpreta. Míralos en el cuadro o en el iDrive, y apunta aquí lo que hagas.";

    private const string UnpublishedIntervals =
        "La aplicación no lee los intervalos de servicio de este coche: el fabricante no publica dónde los guarda. Míralos en el " +
        "cuadro o en la pantalla, y apunta aquí lo que hagas.";

    private static readonly string[] MileageNames = ["IKMRE0", "IKMRE1", "IKMRE2", "IKMRE3", "IKMRE4"];

    public VehicleCard Card()
    {
        var vehicle = store.CurrentVehicle();
        if (vehicle is null)
        {
            return new(null, null, null, null, null, null, null, 0);
        }

        var modules = store.Modules(vehicle.Id);
        var engine = modules.FirstOrDefault(m => m.Address == vehicle.Model.EngineAddress);
        var odometer = store.LatestOdometer(vehicle.Id);
        return new(
            vehicle.Vin is null ? null : Vin.Mask(vehicle.Vin), odometer?.Km, odometer?.At, engine?.Sgbd,
            engine?.PartNumber, engine?.ProductionDate, store.LatestFullScan(vehicle.Id)?.StartedAt, modules.Count);
    }

    public string? FullVin() => store.CurrentVehicle()?.Vin;

    public ServiceView Service()
    {
        var model = cars.Current;
        if (model.IntervalModules.Count == 0)
        {
            return new([], [], model.NeedsBmwData ? UnknownIntervals : UnpublishedIntervals);
        }

        var vehicle = store.CurrentVehicle();
        var good = vehicle is null ? [] : store.LatestIntervals(vehicle.Id);
        var latest = vehicle is null ? [] : store.LatestReads(vehicle.Id);
        var known = vehicle is null ? [] : store.Modules(vehicle.Id).ToDictionary(m => (byte)m.Address);

        var scanned = vehicle is not null && store.LatestFullScan(vehicle.Id) is not null;
        var items = new List<ServiceItem>();
        var sources = new List<ServiceSource>();
        foreach (var address in model.IntervalModules)
        {
            var name = model.Module(address).ShortName;
            var attempt = latest.FirstOrDefault(r => r.Module.Address == address)?.Module;
            var read = good.FirstOrDefault(r => r.Address == address);
            var problem = attempt switch
            {
                null => scanned ? "No contestó al escanear." : "Sin leer: escanea el coche.",
                { Status: not ResultStatus.Ok } => "No contestó en la última lectura.",
                { IntervalsStatus: null } => "Sin leer: escanea el coche.",
                { IntervalsStatus: not ResultStatus.Ok } => attempt.IntervalsProblem ?? "No se pudieron leer.",
                _ => null,
            };
            sources.Add(new ServiceSource(address, name, read.Intervals is null ? null : read.At, problem));
            if (read.Intervals is null)
            {
                continue;
            }

            var variant = known.TryGetValue(address, out var module) && module.Sgbd is { } sgbd
                ? profile.Store?.Variant(sgbd)
                : null;
            items.AddRange(read.Intervals.Select(i =>
            {
                var kind = variant?.CbsKinds.GetValueOrDefault(i.Kind);
                var label = kind is null
                    ? $"Servicio n.º {i.Kind}"
                    : ServiceKinds.Spanish(kind.ShortName) ?? kind.Name;
                return new ServiceItem(address, name, i.Kind, label, kind?.ShortName, i.Unit, i.Remaining,
                    i.PercentAvailable, i.ResetCount, i.TotalThousandKm, i.DueMonth, i.DueYear, read.At);
            }));
        }

        // Lo vencido (quedan menos de cero) va delante; el resto, por lo que queda disponible.
        return new([.. items.OrderByDescending(i => i.Remaining < 0).ThenBy(i => i.PercentAvailable)
            .ThenBy(i => i.Remaining)], sources);
    }

    public FilterView Filter()
    {
        if (!cars.Current.ParticulateFilter)
        {
            return new(null, null, null, [], [], null, null, null, "Los valores del filtro de partículas solo se leen en los diésel.");
        }

        var vehicle = store.CurrentVehicle();
        var readings = vehicle is null ? [] : store.FilterReadings(vehicle.Id, 20);
        var latest = readings.Count > 0 ? readings[0] : default;
        var good = readings.FirstOrDefault(r => r.Reading.Values.Count > 0);
        var problem = latest.Reading?.Problem;
        if (good.Reading is null)
        {
            return new(null, latest.Reading?.Sgbd, problem, [], [], null, null, null, NoEngineValues(vehicle));
        }

        var reading = good.Reading;
        var engine = profile.Store?.Variant(reading.Sgbd);
        var validated = catalog.Validated(vehicle?.Vin, reading.Sgbd);
        var byName = reading.Values.ToDictionary(v => v.Name, StringComparer.Ordinal);
        var values = FilterReading.Parameters
            .Where(n => byName.ContainsKey(n) && !MileageNames.Contains(n)
                && n is not ("PFltRgn_numRgn" or "ISRBF" or "CoEOM_stOpModeAct"))
            .Select(n => Value(engine, byName[n], validated.ContainsKey(n)))
            .ToList();
        var mileage = MileageNames
            .Select(n => byName.GetValueOrDefault(n)?.Value ?? 0)
            .Where(metres => metres > 0)
            .Select(metres => (int)Math.Round(metres / 1000))
            .ToList();
        var status = byName.GetValueOrDefault("CoEOM_stOpModeAct") is { } register
            ? "0x" + ((uint)register.Value).ToString("X8", CultureInfo.InvariantCulture)
            : null;
        return new(good.At, reading.Sgbd, ReferenceEquals(latest.Reading, reading) ? null : problem, values, mileage,
            State(byName, "PFltRgn_numRgn"), State(byName, "ISRBF"), status);
    }

    /// <summary>
    /// Por qué no hay valores de la DDE. Si ya se la ha leído y sus tablas no lo permiten, volver a escanear no los traería.
    /// </summary>
    private string NoEngineValues(VehicleRecord? vehicle)
    {
        var engine = vehicle is null
            ? null
            : store.LatestReads(vehicle.Id).FirstOrDefault(r => r.Module.Address == KwpRequests.EngineAddress)?.Module;
        return engine switch
        {
            { Status: ResultStatus.Ok, Immature: true } =>
                $"Los datos de BMW de tu DDE ({engine.Sgbd}) son provisionales: no se leen valores con ellos.",
            { Status: ResultStatus.Ok, Sgbd: null } => profile.Store is null
                ? "Genera los datos de BMW en Conexión y vuelve a escanear."
                : "No se reconoce la variante de tu DDE: no se sabe cómo leer sus valores.",
            { Status: ResultStatus.Ok } => "La DDE no dio los valores del filtro.",
            not null => "La DDE no contestó en el último escaneo.",
            _ => "Sin datos: escanea el coche.",
        };
    }

    private static int? State(Dictionary<string, VehicleReading> values, string name) =>
        values.GetValueOrDefault(name) is { } reading ? (int)reading.Value : null;

    private static FilterValue Value(VariantData? engine, VehicleReading reading, bool validated)
    {
        var parameter = engine?.Parameter(reading.Name);
        var label = parameter is null
            ? reading.Name
            : Translations.Embedded.Parameter(engine!.Sgbd, parameter.Name, parameter.Description)?.Text ?? reading.Name;
        // La distancia desde la última regeneración viene en metros y el tiempo en segundos.
        var (value, unit, digits) = reading.Unit switch
        {
            "m" => (reading.Value / 1000, "km", 0),
            "s" => (reading.Value / 3600, "h", 1),
            "g" => (reading.Value, "g", 1),
            _ => (reading.Value, reading.Unit, 0),
        };
        return new(reading.Name, label, value, unit, digits, validated);
    }
}
