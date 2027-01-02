using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Api;

public sealed record ErrorResponse(string Error);

/// <param name="ReadOnly">El cierre de las escrituras está echado: lo dice el servicio, no se supone.</param>
/// <param name="Car">El coche con el que se trabaja.</param>
/// <param name="Cars">Los que se pueden elegir.</param>
public sealed record AppStateResponse(
    string Version, bool ReadOnly, CarView Car, IReadOnlyList<CarView> Cars, SessionSnapshot Session, ProfileStatus Profile,
    IReadOnlyList<string> Telemetry, RecordingStatus? Recording);

/// <param name="Id">«e90», «f31» o «rapid».</param>
public sealed record CarRequest(string? Id);

public sealed record ConnectRequest(string? Port);

public sealed record JobStarted(string JobId);

public sealed record TelemetryRequest(IReadOnlyList<string> Parameters);

public sealed record ValidationRequest(bool Validated);

public sealed record PanelsRequest(IReadOnlyList<Panel> Panels);

public sealed record ThresholdsRequest(IReadOnlyList<Threshold> Thresholds);

public sealed record RecordingRequest(string? Name, IReadOnlyList<string>? Parameters);

public sealed record MarkerRequest(string? Label);

public sealed record SettingsResponse(string? BmwFolder, IReadOnlyList<string>? MissingBmwFiles);

public sealed record SettingsRequest(string? BmwFolder);

/// <param name="Car">A qué coche se le preguntó, por su identificador; null si se anotó antes de la 2.3.0.</param>
/// <param name="Resent">Se perdió su eco y se envió dos veces.</param>
public sealed record ExportedTelegram(
    DateTimeOffset At, string? Car, string? JobId, string? JobKind, string Address, string Addressing, string Request,
    string? Response, string Status, int? Nrc, double DurationMs, string? Error, bool Resent);

/// <param name="Omitted">Lo más antiguo que no cabe: cero si está todo.</param>
public sealed record AuditExport(
    DateTimeOffset ExportedAt, string Version, DataOrigin Origin, long Omitted, IReadOnlyList<AuditEntry> Audit,
    IReadOnlyList<ExportedTelegram> Telegrams);

public sealed record ModuleView(
    int Address, string ShortName, string Name, ResultStatus Status, string? Problem, string? Sgbd, bool Immature,
    Identification? Identification, string? RawIdentification, ResultStatus FaultsStatus, string? FaultsProblem,
    IReadOnlyList<FaultView>? Faults, ResultStatus InfoStatus)
{
    public static ModuleView From(CarModel model, ModuleScan module, Func<ModuleScan, ScannedFault, FaultView> describe)
    {
        var info = model.Module(module.Address);
        return new ModuleView(module.Address, info.ShortName, info.Name, module.Status, module.Problem, module.Sgbd,
            module.Immature, module.Identification,
            module.RawIdentification is { } raw ? Convert.ToHexString(raw) : null, module.FaultsStatus,
            module.FaultsProblem, module.Faults?.Select(f => describe(module, f)).ToList(), module.InfoStatus);
    }
}

/// <param name="Car">De qué coche es.</param>
public sealed record ScanView(
    long Id, long VehicleId, CarView Car, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, bool Complete, string? Problem,
    int? OdometerKm, double? Voltage, IReadOnlyList<int>? Scope, string? Note, IReadOnlyList<ModuleView> Modules)
{
    public static ScanView From(StoredScan scan, Func<ModuleScan, ScannedFault, FaultView> describe) => new(
        scan.Id, scan.VehicleId, CarView.From(scan.Result.Model), scan.Result.StartedAt, scan.Result.FinishedAt, scan.Result.Complete, scan.Result.Problem,
        scan.Result.OdometerKm, scan.Result.Voltage, scan.Result.Scope?.Select(a => (int)a).ToList(), scan.Note,
        scan.Result.Modules.Select(m => ModuleView.From(scan.Result.Model, m, describe)).ToList());
}

/// <param name="Modules">Direcciones en hexadecimal de los módulos a reintentar; sin ellas, escaneo completo.</param>
/// <param name="StoppedConfirmed">El usuario confirma que el coche está parado; solo cuenta si su electrónica no lo dice.</param>
public sealed record ScanRequest(IReadOnlyList<string>? Modules, bool StoppedConfirmed = false);

/// <param name="Note">Vacía para quitarla.</param>
public sealed record NoteRequest(string? Note);

public sealed record VinResponse(string Vin);

/// <param name="AddEntry">Anotarlo también en el libro.</param>
public sealed record ReminderDoneRequest(DateOnly Date, int? Km, bool AddEntry);
