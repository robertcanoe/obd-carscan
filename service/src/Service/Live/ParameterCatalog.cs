using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Live;

/// <param name="Label">Nombre en español (traducción propia), si lo hay.</param>
/// <param name="Original">Descripción de la base de datos, en alemán.</param>
/// <param name="Note">Aviso sobre un parámetro dudoso.</param>
/// <param name="ValidatedAt">Cuándo dijiste haberlo contrastado en el coche (T-303); null = sin validar.</param>
/// <param name="Digits">Decimales que tienen sentido según la escala.</param>
public sealed record CatalogEntry(
    string Name, int Id, string? Unit, string? Label, string? Original, string? Note, DateTimeOffset? ValidatedAt,
    int Digits);

/// <param name="Available">False sin DDE identificada o con una revisión provisional (T-301).</param>
public sealed record ParameterCatalog(
    bool Available, string? Problem, string? Sgbd, IReadOnlyList<CatalogEntry> Parameters);

/// <summary>El catálogo de parámetros en vivo de la variante de DDE identificada.</summary>
public sealed class CatalogService(DiagnosisSession session, SettingsStore settings, TimeProvider time, LogStore log)
{
    /// <summary>La clave de ajustes con lo que se ha contrastado en el coche.</summary>
    public const string SettingKey = "parameter.validations";

    /// <summary>Anexo A: en una grabación de otro E90 estos dieron valores imposibles.</summary>
    private static readonly Dictionary<string, string> Notes = new(StringComparer.Ordinal)
    {
        ["OBD_PID10_AFS_dmSens"] = "En una grabación de otro E90 dio valores imposibles. Usa la masa de aire por cilindro.",
        ["ITAVP1"] = "En una grabación de otro E90 dio −40 °C en una lectura y 165 °C en otra.",
    };

    private readonly Lock _gate = new();

    public ParameterCatalog Catalog()
    {
        var engine = session.VariantAt(KwpRequests.EngineAddress);
        if (engine is null)
        {
            return new(false, "Todavía no se ha identificado la DDE: conecta y escanea, con el perfil generado.",
                session.SgbdAt(KwpRequests.EngineAddress), []);
        }

        if (engine.IsImmature)
        {
            return new(false, $"La definición de {engine.Sgbd} es provisional: no se leen valores.", engine.Sgbd, []);
        }

        var validated = Validations().GetValueOrDefault(engine.Sgbd) ?? [];
        var entries = engine.Parameters
            .Where(p => p.Size > 0)
            .DistinctBy(p => p.Name)
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => Entry(engine, p, validated))
            .ToList();
        return new(true, null, engine.Sgbd, entries);
    }

    /// <summary>Los parámetros contrastados en el coche con una variante, con su fecha.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Validated(string sgbd) =>
        Validations().GetValueOrDefault(sgbd) ?? [];

    /// <summary>Apunta o retira que un parámetro se ha contrastado en el coche con esta variante.</summary>
    /// <returns>False si el parámetro no existe.</returns>
    public bool Validate(string name, bool validated)
    {
        var engine = session.VariantAt(KwpRequests.EngineAddress);
        if (engine is null || engine.IsImmature || engine.Parameter(name) is null)
        {
            return false;
        }

        lock (_gate)
        {
            var all = Validations();
            if (!all.TryGetValue(engine.Sgbd, out var variant))
            {
                all[engine.Sgbd] = variant = [];
            }

            if (validated)
            {
                variant[name] = time.GetUtcNow();
            }
            else
            {
                variant.Remove(name);
            }

            settings.Set(SettingKey, all);
        }

        log.Audit("parámetro contrastado", new { variante = engine.Sgbd, parametro = name, contrastado = validated });
        return true;
    }

    /// <summary>Nombre legible de un parámetro: la traducción propia o el nombre técnico.</summary>
    public static string Label(VariantData engine, ParameterDefinition parameter) =>
        Translations.Embedded.Parameter(engine.Sgbd, parameter.Name, parameter.Description)?.Text ?? parameter.Name;

    private static CatalogEntry Entry(
        VariantData engine, ParameterDefinition parameter, Dictionary<string, DateTimeOffset> validated) =>
        new(parameter.Name,
            parameter.Id,
            Units.Display(parameter.Unit),
            Translations.Embedded.Parameter(engine.Sgbd, parameter.Name, parameter.Description)?.Text,
            parameter.Description is "" or "-" ? null : parameter.Description,
            Notes.GetValueOrDefault(parameter.Name),
            validated.TryGetValue(parameter.Name, out var at) ? at : null,
            Digits(parameter));

    private static int Digits(ParameterDefinition parameter)
    {
        // Los decimales que permite la escala, pero no más de los que tienen sentido leer en pantalla.
        // La grabación y el CSV guardan el valor completo.
        var step = Math.Abs(parameter.Scale(1) - parameter.Scale(0));
        var resolution = step is > 0 and < 1 ? (int)Math.Ceiling(-Math.Log10(step)) : 0;
        var readable = Units.Display(parameter.Unit) switch
        {
            "rpm" or "km/h" or "°C" or "hPa" or "mbar" or "bar" or "Nm" or "mV" or "km" or "m" => 0,
            "%" or "mg/embolada" or "mg/inyección" or "A" or "g/s" or "g" or "l" or "kg/h" => 1,
            _ => 2,
        };
        return Math.Min(resolution, readable);
    }

    private Dictionary<string, Dictionary<string, DateTimeOffset>> Validations() =>
        settings.Get<Dictionary<string, Dictionary<string, DateTimeOffset>>>(SettingKey) ?? [];
}
