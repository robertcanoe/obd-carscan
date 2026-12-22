using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;

namespace ObdCarScan.Diagnostics.Faults;

public sealed record PCodeInfo(string Code, string? Text);

/// <param name="Name">En español si hay traducción; si no, el original.</param>
/// <param name="Text">Valor enumerado, cuando lo es.</param>
public sealed record EnvironmentReading(string Name, string Original, string? Unit, double? Value, string? Text, long Raw);

public sealed record FaultReading(int MileageKm, IReadOnlyList<EnvironmentReading> Values);

/// <summary>Todo lo que se puede decir de una avería. Lo que no se sabe queda en null: la interfaz dice «no disponible».</summary>
public sealed record FaultDescription(
    string? Original,
    Translation? Translation,
    Severity Severity,
    int? Frequency,
    int? Counter,
    Translation? Symptom,
    PCodeInfo? PCode,
    bool Withheld,
    IReadOnlyList<FaultReading> Records,
    KnowledgeCard? Knowledge);

/// <summary>Une el detalle leído con el perfil, las traducciones y las fichas.</summary>
public sealed class FaultInterpreter(ProfileStore? profile, Translations translations, KnowledgeBase knowledge)
{
    /// <param name="module">Módulo del que salió la avería; fija la variante con la que se interpreta.</param>
    /// <param name="engineCodesValidated">Si el hito 2 confirmó los códigos P y los síntomas de la DDE.</param>
    public FaultDescription Describe(ModuleScan module, ScannedFault fault, bool engineCodesValidated)
    {
        var status = new FaultStatus(fault.Status);
        // Una variante inmadura o desconocida se muestra en bruto (T-111).
        var sgbd = module.Immature ? null : module.Sgbd;
        var variant = sgbd is null ? null : profile?.Variant(sgbd);
        var detail = variant is null ? null : fault.Detail;

        var original = variant?.FaultTexts.GetValueOrDefault(fault.Code);
        var withheld = module.Address == KwpRequests.EngineAddress && !engineCodesValidated;

        Translation? symptom = null;
        PCodeInfo? pcode = null;
        if (!withheld && variant is not null)
        {
            if (detail?.Symptom is { } code && variant.SymptomTexts.GetValueOrDefault(code) is { } german)
            {
                symptom = translations.Symptom(variant.Sgbd, code, german) ?? new Translation(german, "original");
            }

            if (detail?.PCode is { } number and not 0 && profile!.Pcode(number) is { } text)
            {
                pcode = new PCodeInfo(text.Code, text.Text);
            }
        }

        var records = detail?.Records.Select(r => new FaultReading(r.MileageKm,
            r.Values.Select(v => new EnvironmentReading(
                translations.Environment(variant!.Sgbd, v.Id, v.SourceName)?.Text ?? v.SourceName,
                v.SourceName, Units.Display(v.Unit), v.Value, v.Text, v.Raw)).ToList())).ToList() ?? [];

        return new FaultDescription(
            original,
            sgbd is null ? null : translations.Fault(sgbd, fault.Code, original),
            SeverityRule.Evaluate(status, detail?.Frequency),
            detail?.Frequency,
            detail?.Counter,
            symptom,
            pcode,
            withheld && (fault.Detail?.PCode is > 0 || fault.Detail?.Symptom is not null),
            records,
            sgbd is null ? null : knowledge.Find(sgbd, fault.Code));
    }
}
