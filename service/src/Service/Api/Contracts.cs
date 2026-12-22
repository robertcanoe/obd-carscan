using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Api;

public sealed record ErrorResponse(string Error);

public sealed record AppStateResponse(
    string Version, SessionSnapshot Session, ProfileStatus Profile, IReadOnlyList<string> Telemetry);

public sealed record ConnectRequest(string? Port);

public sealed record JobStarted(string JobId);

public sealed record TelemetryRequest(IReadOnlyList<string> Parameters);

public sealed record SettingsResponse(string? BmwFolder, IReadOnlyList<string>? MissingBmwFiles);

public sealed record SettingsRequest(string? BmwFolder);

public sealed record ExportedTelegram(
    DateTimeOffset At, string? JobId, string? JobKind, string Address, string Addressing, string Request,
    string? Response, string Status, int? Nrc, double DurationMs, string? Error);

public sealed record AuditExport(
    DateTimeOffset ExportedAt, string Version, IReadOnlyList<AuditEntry> Audit, IReadOnlyList<ExportedTelegram> Telegrams);

public sealed record FaultView(
    int Code, string CodeHex, int Status, ResultStatus DetailStatus, string? DetailProblem, FaultDetail? Detail,
    string? RawDetail);

public sealed record ModuleView(
    int Address, string ShortName, string Name, ResultStatus Status, string? Problem, string? Sgbd, bool Immature,
    Identification? Identification, string? RawIdentification, ResultStatus FaultsStatus, string? FaultsProblem,
    IReadOnlyList<FaultView>? Faults, ResultStatus InfoStatus)
{
    public static ModuleView From(ModuleScan module)
    {
        var info = E90Modules.Find(module.Address);
        return new ModuleView(module.Address, info.ShortName, info.Name, module.Status, module.Problem, module.Sgbd,
            module.Immature, module.Identification, Hex(module.RawIdentification), module.FaultsStatus,
            module.FaultsProblem,
            module.Faults?.Select(f => new FaultView(f.Code, f.Code.ToString("X4"), f.Status, f.DetailStatus,
                f.DetailProblem, f.Detail, Hex(f.RawDetail))).ToList(),
            module.InfoStatus);
    }

    private static string? Hex(byte[]? data) => data is null ? null : Convert.ToHexString(data);
}

public sealed record ScanView(
    long Id, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, bool Complete, string? Problem, int? OdometerKm,
    IReadOnlyList<ModuleView> Modules)
{
    public static ScanView From(StoredScan scan) => new(scan.Id, scan.Result.StartedAt, scan.Result.FinishedAt,
        scan.Result.Complete, scan.Result.Problem, scan.Result.OdometerKm,
        scan.Result.Modules.Select(ModuleView.From).ToList());
}
