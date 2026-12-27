using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;

namespace ObdCarScan.Diagnostics.Faults;

public sealed record PCodeInfo(string Code, BmwText Text);

/// <param name="Name">En español si hay traducción; si no, el original.</param>
/// <param name="Translated">False si el nombre se queda en alemán.</param>
/// <param name="Text">Valor enumerado, cuando lo es.</param>
public sealed record EnvironmentReading(
    string Name, string Original, bool Translated, string? Unit, double? Value, BmwText? Text, long Raw);

/// <param name="MileageKm">Null si la centralita no lo guarda.</param>
/// <param name="Incomplete">Mandó más datos de los que describen sus tablas.</param>
public sealed record FaultReading(int? MileageKm, IReadOnlyList<EnvironmentReading> Values, bool Incomplete);

/// <summary>Qué detecta la centralita, según las tablas de BMW.</summary>
/// <param name="Specific">Causa concreta de esta avería; si no, síntoma genérico.</param>
public sealed record SymptomReading(string Original, Translation? Translation, bool Specific)
{
    public string Text => Translation?.Text ?? Original;
}

/// <summary>Todo lo que se puede decir de una avería. Lo que no se sabe queda en null: la interfaz dice «no disponible».</summary>
/// <param name="Symptom">Lo que señala el estado, o null si no señala nada descrito.</param>
/// <param name="PossibleCauses">Las causas que BMW asocia al código cuando el estado no señala una.</param>
/// <param name="Extended">Lo que añade el byte de tipo ampliado.</param>
/// <param name="Withheld">Hay código P de la DDE, pero no se muestra hasta contrastarlo en el coche.</param>
public sealed record FaultDescription(
    string? Original,
    Translation? Translation,
    Severity Severity,
    int? Frequency,
    int? Counter,
    SymptomReading? Symptom,
    IReadOnlyList<SymptomReading> PossibleCauses,
    IReadOnlyList<BmwText> Extended,
    PCodeInfo? PCode,
    bool Withheld,
    IReadOnlyList<FaultReading> Records,
    KnowledgeCard? Knowledge)
{
    /// <summary>
    /// La avería en una línea: el sitio y, si se conoce, la causa concreta. Sin ella, códigos distintos se llamarían
    /// igual (17 de la DDE son «Sistema del filtro de partículas»).
    /// </summary>
    public string Title
    {
        get
        {
            var place = Translation?.Text ?? Original ?? "Código sin texto";
            return Symptom is { Specific: true } cause ? $"{place}: {Inline(cause)}" : place;
        }
    }

    /// <summary>Alguna parte de <see cref="Title"/> se queda en alemán.</summary>
    public bool TitleUntranslated => Original is not null
        && (Translation is null || Symptom is { Specific: true, Translation: null });

    /// <summary>En minúscula tras los dos puntos, salvo siglas y textos en alemán.</summary>
    private static string Inline(SymptomReading cause)
    {
        var text = cause.Text;
        return cause.Translation is null || text.Length < 2 || !char.IsLower(text[1])
            ? text
            : char.ToLowerInvariant(text[0]) + text[1..];
    }
}

/// <summary>Une el detalle leído con el perfil, las traducciones y las fichas.</summary>
public sealed class FaultInterpreter(ProfileStore? profile, Translations translations, KnowledgeBase knowledge)
{
    /// <param name="module">Módulo del que salió la avería; fija la variante con la que se interpreta.</param>
    /// <param name="engineCodesValidated">Si en el coche se contrastaron los códigos P de la DDE.</param>
    public FaultDescription Describe(ModuleScan module, ScannedFault fault, bool engineCodesValidated)
    {
        var status = new FaultStatus(fault.Status, module.Protocol);
        // Una variante inmadura o desconocida se muestra en bruto (T-111).
        var variant = module.Immature || module.Sgbd is null ? null : profile?.Variant(module.Sgbd);
        if (variant is null)
        {
            return new FaultDescription(null, null, SeverityRule.Evaluate(status, null), null, null, null, [], [], null,
                false, [], null);
        }

        var detail = fault.Detail;
        var original = variant.FaultTexts.GetValueOrDefault(fault.Code);
        var hasPCode = detail?.PCode is > 0;
        var withheld = hasPCode && module.Address == KwpRequests.EngineAddress && !engineCodesValidated;
        var symptom = FaultSymptoms.Read(variant, fault.Code, status);
        return new FaultDescription(
            original,
            translations.Fault(variant.Sgbd, fault.Code, original),
            SeverityRule.Evaluate(status, detail?.Frequency),
            detail?.Frequency,
            detail?.Counter,
            symptom is null ? null : Localize(variant, symptom),
            symptom is null ? [.. FaultSymptoms.Possible(variant, fault.Code).Select(s => Localize(variant, s))] : [],
            detail?.Extended is { } extended
                ? [.. FaultSymptoms.Extended(variant, extended)
                    .Select(t => new BmwText(t.Text, translations.Extended(variant.Sgbd, t.Mask, t.Text)))]
                : [],
            hasPCode && !withheld && profile!.Pcode(detail!.PCode!.Value) is { } pcode
                ? new PCodeInfo(pcode.Code, new BmwText(PcodeMeaning(pcode), translations.Pcode(pcode.Code, PcodeMeaning(pcode))))
                : null,
            withheld,
            detail?.Records.Select(r => new FaultReading(r.MileageKm, [.. r.Values.Select(v => Localize(variant, v))], r.Incomplete))
                .ToList() ?? [],
            // Sin texto en esta variante no se sabe qué es el código: una ficha sería una suposición.
            original is null ? null : knowledge.Find(variant.Sgbd, fault.Code));
    }

    /// <summary>La tabla repite el código delante de su texto.</summary>
    private static string PcodeMeaning(PcodeText pcode) =>
        pcode.Text.StartsWith(pcode.Code, StringComparison.Ordinal) ? pcode.Text[pcode.Code.Length..].Trim() : pcode.Text;

    private SymptomReading Localize(VariantData variant, SymptomEntry entry) => new(
        entry.Text,
        entry.Specific
            ? translations.Type(variant.Sgbd, entry.Key, entry.Text)
            : translations.Symptom(variant.Sgbd, entry.Key, entry.Text),
        entry.Specific);

    private EnvironmentReading Localize(VariantData variant, EnvironmentValue value)
    {
        var name = translations.Environment(variant.Sgbd, value.Id, value.SourceName)?.Text;
        var list = variant.Environment.GetValueOrDefault(value.Id)?.ListTable;
        return new EnvironmentReading(name ?? value.SourceName, value.SourceName, name is not null,
            Units.Display(value.Unit), value.Value,
            value.Text is null || list is null
                ? null
                : new BmwText(value.Text, translations.Value(variant.Sgbd, list, (long)(value.Value ?? 0), value.Text)),
            value.Raw);
    }
}
