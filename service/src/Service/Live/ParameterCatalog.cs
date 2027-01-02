using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Live;

/// <param name="Label">Nombre en español, si lo hay: una traducción propia o el que tiene en la norma OBD-II.</param>
/// <param name="Original">Descripción de la base de datos de BMW, en alemán; null si no la hay.</param>
/// <param name="Note">Aviso sobre un parámetro dudoso.</param>
/// <param name="ValidatedAt">Cuándo dijiste haberlo contrastado en este coche (T-303); null = sin validar.</param>
/// <param name="Digits">Decimales que tienen sentido según la escala.</param>
public sealed record CatalogEntry(
    string Name, int Id, string? Unit, string? Label, string? Original, string? Note, DateTimeOffset? ValidatedAt,
    int Digits);

/// <param name="Available">False sin motor identificado o con una revisión provisional de sus tablas (T-301).</param>
public sealed record ParameterCatalog(
    bool Available, string? Problem, string? Sgbd, IReadOnlyList<CatalogEntry> Parameters);

/// <summary>El catálogo de parámetros en vivo del motor identificado.</summary>
public sealed class CatalogService(
    DiagnosisSession session, SettingsStore settings, RecordingStore recordings, TimeProvider time, LogStore log)
{
    /// <summary>La clave de ajustes con lo que se ha contrastado en el coche.</summary>
    public const string SettingKey = "parameter.validations";

    /// <summary>Anexo A: en una grabación de otro E90 estos dieron valores imposibles.</summary>
    private static readonly Dictionary<string, string> Notes = new(StringComparer.Ordinal)
    {
        ["OBD_PID10_AFS_dmSens"] = "En una grabación de otro E90 dio valores imposibles. Usa la masa de aire por cilindro.",
        ["ITAVP1"] = "En una grabación de otro E90 dio −40 °C en una lectura y 165 °C en otra.",
    };

    /// <summary>
    /// De lo que miran estos dependen las escrituras, y verlos a cero no prueba nada: hay que haberlos visto moverse.
    /// </summary>
    private static (double AtLeast, string How)? SeenMoving(CarModel model, string name) =>
        name == model.SpeedParameter
            ? (20, "Para dar por contrastada la velocidad hace falta haberla visto por encima de 20 km/h: graba un trayecto y " +
                "compárala con el cuadro.")
        : name == model.EngineSpeedParameter
            ? (500, "Para dar por contrastado el régimen hace falta haberlo visto con el motor en marcha.")
        : null;

    private readonly Lock _gate = new();

    public ParameterCatalog Catalog()
    {
        var engine = session.Engine;
        var model = session.Model;
        if (engine is null)
        {
            return new(false, model.NeedsBmwData
                    ? $"Todavía no se ha identificado {model.EngineName}: conecta y escanea, con el perfil generado."
                    : $"Todavía no se ha identificado {model.EngineName}: conecta el adaptador al coche y pon el contacto.",
                session.SgbdAt(model.EngineAddress), []);
        }

        if (engine.IsImmature)
        {
            return new(false, $"La definición de {engine.Sgbd} es provisional: no se leen valores.", engine.Sgbd, []);
        }

        var validated = Validated(session.Vehicle?.Vin, engine.Sgbd);
        var entries = engine.Parameters
            .Where(p => p.Size > 0)
            .DistinctBy(p => p.Name)
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => Entry(engine, p, validated))
            .ToList();
        return new(true, null, engine.Sgbd, entries);
    }

    /// <summary>Los parámetros contrastados en un coche con una variante de motor, con su fecha.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> Validated(string? vin, string sgbd) =>
        vin is null ? new Dictionary<string, DateTimeOffset>() : Validations().GetValueOrDefault(Car(vin, sgbd)) ?? [];

    public bool Exists(string name) =>
        session.Engine is { IsImmature: false } engine && engine.Parameter(name) is not null;

    /// <summary>Apunta o retira que un parámetro se ha contrastado en el coche conectado.</summary>
    /// <returns>Null, o por qué no se puede dar por contrastado.</returns>
    public string? Validate(string name, bool validated)
    {
        var engine = session.Engine!;
        if (session.Vehicle?.Vin is not { } vin)
        {
            return "Escanea antes el coche: lo que se contrasta se apunta a su bastidor.";
        }

        if (validated && NotSeen(name) is { } problem)
        {
            return problem;
        }

        lock (_gate)
        {
            var all = Validations();
            if (!all.TryGetValue(Car(vin, engine.Sgbd), out var variant))
            {
                all[Car(vin, engine.Sgbd)] = variant = [];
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

        log.Audit("parámetro contrastado", new
        {
            variante = engine.Sgbd,
            parametro = name,
            contrastado = validated,
            maximoVisto = session.Highest(name),
        });
        return null;
    }

    private string? NotSeen(string name)
    {
        if (SeenMoving(session.Model, name) is not var (least, how))
        {
            return session.Highest(name) is null && Recorded(name) is null
                ? "Míralo antes en vivo en este coche y compáralo."
                : null;
        }

        return session.Highest(name) >= least || Recorded(name) >= least ? null : how;
    }

    private double? Recorded(string name) => recordings.Highest(session.Vehicle!.Id, name);

    private static string Car(string vin, string sgbd) => $"{vin}|{sgbd}";

    /// <summary>Nombre legible de un parámetro: el nombre en español o, si no lo hay, el técnico.</summary>
    public static string Label(VariantData engine, ParameterDefinition parameter) => Spanish(engine, parameter) ?? parameter.Name;

    private static string? Spanish(VariantData engine, ParameterDefinition parameter) => engine.OwnTexts
        ? parameter.Description
        : Translations.Embedded.Parameter(engine.Sgbd, parameter.Name, parameter.Description)?.Text;

    private static CatalogEntry Entry(
        VariantData engine, ParameterDefinition parameter, IReadOnlyDictionary<string, DateTimeOffset> validated) =>
        new(parameter.Name,
            parameter.Id,
            Units.Display(parameter.Unit),
            Spanish(engine, parameter),
            !engine.OwnTexts && Described(parameter) ? parameter.Description : null,
            engine.Protocol == DiagnosticProtocol.Kwp ? Notes.GetValueOrDefault(parameter.Name) : null,
            validated.TryGetValue(parameter.Name, out var at) ? at : null,
            Digits(parameter));

    /// <summary>A algunos, las tablas de BMW les ponen como descripción su propio nombre: no dicen qué son.</summary>
    private static bool Described(ParameterDefinition parameter) =>
        parameter.Description is not ("" or "-")
        && !string.Equals(parameter.Description.Replace(' ', '_'), parameter.Name, StringComparison.OrdinalIgnoreCase);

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
