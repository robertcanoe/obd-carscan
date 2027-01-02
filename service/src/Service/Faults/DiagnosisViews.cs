using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Settings;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Faults;

/// <summary>Convierte lo guardado en lo que ve el usuario. No lee del coche.</summary>
public sealed class DiagnosisViews(ScanStore store, ProfileManager profile, Milestones milestones, CarSelection cars)
{
    /// <summary>Interpreta averías de un coche; los códigos P de una DDE solo se enseñan si se contrastaron en él.</summary>
    private sealed class Reader(FaultInterpreter interpreter, bool engineCodes)
    {
        public FaultDescription Describe(ModuleScan module, ScannedFault fault) =>
            interpreter.Describe(module, fault, engineCodes);
    }

    private Reader ReaderFor(VehicleRecord? vehicle) => new(
        new FaultInterpreter(profile.For(vehicle?.Model ?? cars.Current), Translations.Embedded, KnowledgeBase.Embedded),
        milestones.EngineCodesValidated(vehicle?.Vin));

    public InventoryView Inventory()
    {
        var vehicle = store.CurrentVehicle();
        var reads = vehicle is null ? [] : store.LatestReads(vehicle.Id);
        var answered = vehicle is null ? [] : store.Modules(vehicle.Id).ToDictionary(m => (byte)m.Address);
        var reader = ReaderFor(vehicle);
        var addresses = reads.Select(r => r.Module.Address)
            .Union(cars.Current.Modules.Where(m => m.Core).Select(m => m.Address))
            .Order();
        var modules = new List<ModuleSummary>();
        var silent = new List<string>();
        foreach (var address in addresses)
        {
            var read = reads.FirstOrDefault(r => r.Module.Address == address);
            if (read?.Module.Status == ResultStatus.NotInstalled)
            {
                silent.Add(cars.Current.Module(address).ShortName);
                continue;
            }

            modules.Add(Summarize(address, read, answered.GetValueOrDefault(address), reader));
        }

        return new InventoryView(vehicle is null ? null : store.LatestFullScan(vehicle.Id), modules, silent);
    }

    public ModuleDetailView? Module(byte address)
    {
        var vehicle = store.CurrentVehicle();
        var read = vehicle is null ? null : store.LatestReads(vehicle.Id).FirstOrDefault(r => r.Module.Address == address);
        if (read is null && !cars.Current.Module(address).Core)
        {
            return null;
        }

        var remembered = vehicle is null ? null : store.Modules(vehicle.Id).FirstOrDefault(m => m.Address == address);
        var reader = ReaderFor(vehicle);
        var summary = Summarize(address, read, remembered, reader);
        var module = read?.Module;
        var variant = module is null or { Immature: true } or { Sgbd: null }
            ? null
            : profile.For(cars.Current)?.Variant(module.Sgbd!, module.Identification);
        return new ModuleDetailView(
            summary,
            module?.Identification,
            module?.Identification?.Supplier is { } supplier ? variant?.Suppliers.GetValueOrDefault(supplier) : null,
            Hex(module?.RawIdentification),
            module?.FaultsStatus ?? ResultStatus.Ok,
            module?.FaultsProblem,
            module?.Faults?.Select(f => Fault(reader, module, f, History(vehicle!.Id, address, f.Code))).ToList(),
            module?.InfoStatus ?? ResultStatus.Ok,
            module?.Info?.Select(e => new InfoEntryView(e.Code, cars.Current.FaultCode(address, e.Code), FaultStatusView.From(e.Status),
                variant?.InfoTexts.GetValueOrDefault(e.Code) is { } text
                    ? new BmwText(text, Translations.Embedded.Info(variant.Sgbd, e.Code, text))
                    : null)).ToList());
    }

    /// <summary>Cómo se llama una avería: en español si hay traducción; si no, como la describe la base de datos.</summary>
    public (string Text, bool Original) FaultName(ModuleScan module, ScannedFault fault)
    {
        var description = ReaderFor(null).Describe(module, fault);
        return (description.Title, description.TitleUntranslated);
    }

    /// <summary>Las averías de la última lectura de cada módulo, las más graves primero.</summary>
    public IReadOnlyList<ModuleFaultView> Faults()
    {
        if (store.CurrentVehicle() is not { } vehicle)
        {
            return [];
        }

        var reader = ReaderFor(vehicle);
        return store.LatestReads(vehicle.Id)
            .Where(r => r.Module is { Status: ResultStatus.Ok, Faults: not null })
            .SelectMany(r => r.Module.Faults!.Select(f => new ModuleFaultView(
                r.Module.Address,
                cars.Current.Module(r.Module.Address).ShortName,
                r.ScanId,
                r.At,
                Fault(reader, r.Module, f, History(vehicle.Id, r.Module.Address, f.Code)))))
            .OrderByDescending(f => f.Fault.Severity.Level)
            .ThenBy(f => f.Address)
            .ThenBy(f => f.Fault.Code)
            .ToList();
    }

    public ScanView? Scan(long id)
    {
        if (store.Get(id) is not { } scan)
        {
            return null;
        }

        var reader = ReaderFor(store.Vehicle(scan.VehicleId));
        return ScanView.From(scan, (module, fault) => Fault(reader, module, fault, null));
    }

    public DiffView? Diff(long from, long to)
    {
        if (store.Get(from) is not { } first || store.Get(to) is not { } second)
        {
            return null;
        }

        if (first.VehicleId != second.VehicleId)
        {
            return new DiffView(from, to, first.Result.StartedAt, second.Result.StartedAt,
                "Son lecturas de dos coches distintos: no se comparan.", []);
        }

        var model = second.Result.Model;
        var reader = ReaderFor(store.Vehicle(first.VehicleId));
        var modules = ScanComparison.Compare(first.Result, second.Result).Select(comparison =>
        {
            var before = first.Result.Modules.FirstOrDefault(m => m.Address == comparison.Address);
            var after = second.Result.Modules.FirstOrDefault(m => m.Address == comparison.Address);

            DiffFaultView View(ComparedFault fault)
            {
                var module = fault.After is null ? before! : after!;
                var scanned = module.Faults!.First(f => f.Code == fault.Code);
                var description = reader.Describe(module, scanned);
                var protocol = model.ProtocolOf(comparison.Address);
                return new DiffFaultView(fault.Code, CarModel.FaultCode(protocol, fault.Code),
                    description.Title,
                    fault.Before is { } b ? FaultStatusView.From(new FaultStatus(b, protocol)) : null,
                    fault.After is { } a ? FaultStatusView.From(new FaultStatus(a, protocol)) : null);
            }

            return new ModuleDiffView(comparison.Address, model.Module(comparison.Address).ShortName,
                comparison.Comparable, comparison.Reason, comparison.New.Select(View).ToList(),
                comparison.Gone.Select(View).ToList(), comparison.Persistent.Select(View).ToList());
        }).ToList();

        return new DiffView(from, to, first.Result.StartedAt, second.Result.StartedAt, null, modules);
    }

    private ModuleSummary Summarize(byte address, ModuleRead? read, ModuleRecord? remembered, Reader reader)
    {
        var info = cars.Current.Module(address);
        var module = read?.Module;
        var state = module switch
        {
            null => ModuleState.NotScanned,
            { Status: ResultStatus.NoResponse } => ModuleState.NoResponse,
            { Status: not ResultStatus.Ok } or { Faults: null } => ModuleState.Unreadable,
            { Faults.Count: 0 } => ModuleState.NoFaults,
            _ => ModuleState.Faults,
        };
        var severities = module?.Faults?
            .Select(f => reader.Describe(module, f).Severity.Level)
            .ToList() ?? [];
        var sgbd = module?.Status == ResultStatus.Ok ? module.Sgbd : remembered?.Sgbd;
        return new ModuleSummary(
            address,
            info.ShortName,
            info.Name,
            info.SafetyProtected,
            info.NoWriteReason,
            state,
            Identified: sgbd is not null,
            sgbd,
            module?.Immature ?? false,
            module?.Identification?.PartNumber ?? remembered?.PartNumber,
            module?.Identification?.ProductionDate ?? remembered?.ProductionDate,
            module?.Faults?.Count ?? 0,
            module?.Faults?.Count(f => new FaultStatus(f.Status, module.Protocol).IsPresent) ?? 0,
            severities.Count == 0 ? null : severities.Max(),
            read?.At,
            read?.ScanId,
            module?.Problem ?? module?.FaultsProblem,
            remembered?.LastSeen);
    }

    private FaultView Fault(
        Reader reader, ModuleScan module, ScannedFault fault, IReadOnlyList<FaultHistoryView>? history)
    {
        var description = reader.Describe(module, fault);
        return new FaultView(
            fault.Code,
            CarModel.FaultCode(module.Protocol, fault.Code),
            FaultStatusView.From(new FaultStatus(fault.Status, module.Protocol)),
            description.Severity,
            description.Title,
            description.TitleUntranslated,
            description.Original,
            description.Translation,
            description.Symptom,
            description.PossibleCauses,
            description.Extended,
            description.PCode,
            description.Withheld,
            description.Frequency,
            description.Counter,
            fault.Detail?.Urgency,
            description.Records,
            description.Knowledge,
            fault.DetailStatus,
            fault.DetailProblem,
            Hex(fault.RawDetail),
            history,
            description.Unnamed?.Hint);
    }

    private IReadOnlyList<FaultHistoryView> History(long vehicleId, byte address, int code) =>
        store.History(vehicleId, address, code)
            .Select(h => new FaultHistoryView(h.ScanId, h.At, h.Read,
                h.Status is { } status ? FaultStatusView.From(new FaultStatus((byte)status, cars.Current.ProtocolOf(address))) : null))
            .ToList();

    private static string? Hex(byte[]? data) => data is null ? null : Convert.ToHexString(data);
}
