using System.Collections.Concurrent;
using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Profile;

/// <summary>
/// Las tablas de los coches con adaptador OBD. Son propias y van dentro del programa: no hay nada que generar. Del motor, lo que
/// define la norma OBD-II; de las demás centralitas del grupo Volkswagen solo se sabe cómo preguntarles, porque el fabricante no
/// publica qué significan sus números de avería.
/// </summary>
public sealed class ObdTables : IVariantTables
{
    /// <summary>El motor, por la norma OBD-II.</summary>
    public const string EngineVariant = "obd2";

    /// <summary>Cualquier otra centralita del grupo Volkswagen.</summary>
    public const string ModuleVariant = "vag-uds";

    /// <param name="Codes">Código, como «P0301», y qué quiere decir.</param>
    private sealed record CodeFile(string Review, Dictionary<string, string> Codes);

    private readonly Dictionary<string, VariantData> _variants;

    /// <summary>El motor con los valores que ha dicho que tiene: por lista de valores.</summary>
    private readonly ConcurrentDictionary<string, VariantData> _engines = new(StringComparer.Ordinal);

    private ObdTables()
    {
        var texts = new Dictionary<int, string>();
        // Los códigos de la norma son iguales en todas las marcas: valen los que ya estaban traducidos para los BMW.
        foreach (var (code, entry) in Translations.Embedded.StandardCodes)
        {
            if (ObdCode.Parse(code) is { } number && ObdCode.IsStandard(number))
            {
                texts[number] = entry;
            }
        }

        foreach (var file in EmbeddedData.Load<CodeFile>("obd/"))
        {
            foreach (var (code, text) in file.Codes)
            {
                texts[ObdCode.Parse(code) ?? throw new InvalidDataException($"«{code}» no es un código.")] = text;
            }
        }

        _variants = new Dictionary<string, VariantData>(StringComparer.Ordinal)
        {
            [EngineVariant] = Create(EngineVariant, "Motor, por OBD-II", DiagnosticProtocol.Obd, texts, ObdValues.All),
            [ModuleVariant] = Create(ModuleVariant, "Centralita del grupo Volkswagen", DiagnosticProtocol.Vag, new Dictionary<int, string>(), []),
        };
    }

    private static readonly Lazy<ObdTables> Lazy = new(() => new ObdTables());

    public static ObdTables Instance => Lazy.Value;

    public string? Recognize(byte address, Identification identification) =>
        address == ObdRequests.EngineAddress ? EngineVariant : ModuleVariant;

    public VariantData? Variant(string sgbd, Identification? identification = null) =>
        sgbd == EngineVariant && identification?.Values is { } values ? Engine(values) : _variants.GetValueOrDefault(sgbd);

    /// <summary>Lo de BMW: aquí el código ya es el estándar.</summary>
    public PcodeText? Pcode(ushort code) => null;

    /// <summary>El motor, solo con los valores que ha dicho que tiene.</summary>
    private VariantData Engine(string values) => _engines.GetOrAdd(values, list =>
    {
        var available = Convert.FromHexString(list).ToHashSet();
        var engine = _variants[EngineVariant];
        return Create(EngineVariant, engine.EcuName, engine.Protocol, engine.FaultTexts,
            [.. engine.Parameters.Where(p => available.Contains(ObdValues.Pid(p)))]);
    });

    private static VariantData Create(
        string sgbd, string name, DiagnosticProtocol protocol, IReadOnlyDictionary<int, string> faults,
        IReadOnlyList<ParameterDefinition> parameters) => new()
        {
            Sgbd = sgbd,
            EcuName = name,
            IsImmature = false,
            Protocol = protocol,
            OwnTexts = true,
            Fingerprint = "",
            FaultTexts = faults,
            InfoTexts = new Dictionary<int, string>(),
            Services = DocumentedServices.FaultDetail,
            EnvironmentByCode = new Dictionary<int, IReadOnlyList<ushort>>(),
            Environment = new Dictionary<ushort, EnvironmentDefinition>(),
            Lists = new Dictionary<string, IReadOnlyDictionary<long, string>>(),
            Parameters = parameters,
            CbsKinds = new Dictionary<byte, CbsKind>(),
        };
}
