using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Faults;

/// <param name="Permanent">Solo la quita el propio coche, cuando comprueba que ya no falla. Solo se sabe en OBD-II.</param>
public sealed record FaultStatusView(
    int Raw, FaultPresence Presence, bool TestNotCompleted, bool WarningLamp, bool Present, bool Permanent)
{
    public static FaultStatusView From(FaultStatus status) => new(
        status.Raw, status.Presence, status.TestNotCompleted, status.WarningLamp, status.IsPresent, status.Permanent);
}

/// <param name="Read">False si ese día no se pudo leer la lista: no significa que la avería no estuviera.</param>
public sealed record FaultHistoryView(long ScanId, DateTimeOffset At, bool Read, FaultStatusView? Status);

/// <param name="Title">El sitio y la causa concreta en una línea.</param>
/// <param name="TitleUntranslated">Alguna parte del título se queda en alemán.</param>
/// <param name="Original">Texto de BMW en alemán, o null si la variante no se reconoce o el coche no es un BMW.</param>
/// <param name="Symptom">Qué detecta la centralita según el estado y las tablas de BMW, o null.</param>
/// <param name="PossibleCauses">Si el estado no señala una causa, las que BMW asocia al código.</param>
/// <param name="Extended">Lo que añade el byte de tipo ampliado.</param>
/// <param name="Withheld">Hay código P de la DDE sin contrastar en el coche y no se muestra.</param>
/// <param name="Counter">Contador de olvido (serie E) o ciclos seguidos sin repetirse (serie F).</param>
/// <param name="Urgency">Lo que pide BMW: 1 próxima visita al taller, 2 próxima parada, 4 de inmediato; null si no lo dice.</param>
/// <param name="Hint">Si no tiene nombre, por qué y qué se puede hacer con su número.</param>
public sealed record FaultView(
    int Code,
    string CodeHex,
    FaultStatusView Status,
    Severity Severity,
    string Title,
    bool TitleUntranslated,
    string? Original,
    Translation? Translation,
    SymptomReading? Symptom,
    IReadOnlyList<SymptomReading> PossibleCauses,
    IReadOnlyList<BmwText> Extended,
    PCodeInfo? PCode,
    bool Withheld,
    int? Frequency,
    int? Counter,
    int? Urgency,
    IReadOnlyList<FaultReading> Records,
    KnowledgeCard? Knowledge,
    ResultStatus DetailStatus,
    string? DetailProblem,
    string? RawDetail,
    IReadOnlyList<FaultHistoryView>? History,
    string? Hint);

public enum ModuleState
{
    /// <summary>Lo llevan todos los de su modelo y aún no se ha leído.</summary>
    NotScanned,
    NoResponse,
    /// <summary>Contestó, pero sus averías no se pudieron leer.</summary>
    Unreadable,
    NoFaults,
    Faults,
}

/// <param name="NoWriteReason">Por qué la aplicación no escribe nunca en este módulo; null si puede llegar a hacerlo.</param>
public sealed record ModuleSummary(
    int Address,
    string ShortName,
    string Name,
    bool SafetyProtected,
    string? NoWriteReason,
    ModuleState State,
    bool Identified,
    string? Sgbd,
    bool Immature,
    string? PartNumber,
    DateOnly? ProductionDate,
    int FaultCount,
    int PresentCount,
    SeverityLevel? WorstSeverity,
    DateTimeOffset? ReadAt,
    long? ScanId,
    string? Problem,
    DateTimeOffset? LastAnswered);

/// <param name="LastScan">El último escaneo completo, o null si no se ha hecho ninguno.</param>
/// <param name="Silent">
/// Las que se buscaron y no contestaron, sin que conste que el coche las lleve. No se sabe si no están o si no se pueden leer.
/// </param>
public sealed record InventoryView(ScanSummary? LastScan, IReadOnlyList<ModuleSummary> Modules, IReadOnlyList<string> Silent);

public sealed record InfoEntryView(int Code, string CodeHex, FaultStatusView Status, BmwText? Text);

/// <param name="Supplier">Quién la fabricó, según la tabla de su variante; null si no lo dice.</param>
public sealed record ModuleDetailView(
    ModuleSummary Summary,
    Identification? Identification,
    string? Supplier,
    string? RawIdentification,
    ResultStatus FaultsStatus,
    string? FaultsProblem,
    IReadOnlyList<FaultView>? Faults,
    ResultStatus InfoStatus,
    IReadOnlyList<InfoEntryView>? Info);

public sealed record ModuleFaultView(int Address, string ModuleName, long ScanId, DateTimeOffset ReadAt, FaultView Fault);

public sealed record DiffFaultView(int Code, string CodeHex, string? Title, FaultStatusView? Before, FaultStatusView? After);

public sealed record ModuleDiffView(
    int Address,
    string ShortName,
    bool Comparable,
    string? Reason,
    IReadOnlyList<DiffFaultView> New,
    IReadOnlyList<DiffFaultView> Gone,
    IReadOnlyList<DiffFaultView> Persistent);

/// <param name="Problem">Por qué no se pueden comparar, o null.</param>
public sealed record DiffView(
    long From, long To, DateTimeOffset FromAt, DateTimeOffset ToAt, string? Problem, IReadOnlyList<ModuleDiffView> Modules);
