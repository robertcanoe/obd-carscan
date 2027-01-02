using System.Globalization;
using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Vehicle;

/// <summary>Cómo se habla con una centralita.</summary>
public enum DiagnosticProtocol
{
    /// <summary>KWP2000 sobre D-CAN: la serie E de BMW desde 2007. Códigos de avería de dos bytes.</summary>
    Kwp,
    /// <summary>UDS (ISO 14229) como lo usa BMW: la serie F. Códigos de avería de tres bytes.</summary>
    Uds,
    /// <summary>OBD-II (ISO 15031-5): el motor de cualquier coche. Códigos estándar, como «P0301».</summary>
    Obd,
    /// <summary>UDS como lo usa el grupo Volkswagen: los tres bytes del código son un número propio, sin descripción pública.</summary>
    Vag,
}

/// <summary>Con qué se conecta el portátil al coche.</summary>
public enum CableKind
{
    /// <summary>El cable K+DCAN de los BMW. Solo sabe hablar con ellos.</summary>
    KDcan,
    /// <summary>Un adaptador OBD con órdenes de texto: un OBDLink o un ELM327.</summary>
    Obd,
}

public static class CableKinds
{
    /// <summary>Cómo se llama en los mensajes. Quien tiene los dos no debe enchufar el que no es.</summary>
    public static string Word(this CableKind kind) => kind == CableKind.Obd ? "adaptador" : "cable";
}

/// <summary>
/// Un coche que la aplicación sabe leer: qué módulos puede llevar, con qué cable y cómo se les pregunta. Los dos BMW llevan un motor
/// N47 y muchos de sus valores se llaman igual, pero sus centralitas son de generaciones distintas; el Škoda es de otra marca.
/// </summary>
public sealed class CarModel
{
    private readonly Dictionary<byte, ModuleInfo> _byAddress;

    private CarModel(IReadOnlyList<ModuleInfo> modules)
    {
        Modules = modules;
        _byAddress = modules.ToDictionary(m => m.Address);
    }

    /// <summary>Con el que se guarda y se nombra en los ficheros: no cambia nunca.</summary>
    public required string Id { get; init; }

    /// <summary>«BMW».</summary>
    public required string Make { get; init; }

    /// <summary>«320d», la versión.</summary>
    public required string Version { get; init; }

    /// <summary>«E90», la generación; en el Škoda, su motor.</summary>
    public required string Chassis { get; init; }

    /// <summary>«2009», para distinguirlos de un vistazo.</summary>
    public required string Year { get; init; }

    /// <summary>«Berlina» o «Touring».</summary>
    public required string Body { get; init; }

    public required CableKind Cable { get; init; }

    public required DiagnosticProtocol Protocol { get; init; }

    /// <summary>La electrónica del motor: de ella salen la velocidad y la tensión.</summary>
    public required byte EngineAddress { get; init; }

    /// <summary>Cómo se la nombra, con su artículo: «la DDE» en un diésel de BMW.</summary>
    public required string EngineName { get; init; }

    /// <summary>Lo mismo, para empezar una frase.</summary>
    public string EngineNameFirst => char.ToUpperInvariant(EngineName[0]) + EngineName[1..];

    /// <summary>
    /// A quién se le pregunta si nadie contesta a la búsqueda inicial: en los BMW, el motor y la pasarela por la que pasa la diagnosis
    /// hacia las demás; en el Škoda, donde ya se ha preguntado al motor, solo la pasarela. Si estas callan, el coche duerme.
    /// </summary>
    public required IReadOnlyList<byte> Sentinels { get; init; }

    /// <summary>La centralita a la que se le pide el bastidor.</summary>
    public required byte VinAddress { get; init; }

    /// <summary>
    /// Las que guardan los intervalos de servicio (F-41). Solo en la serie E: en la F BMW cambió el formato, y en el Škoda no se conoce;
    /// no hay ninguna fuente con la que comprobar cómo se interpretan.
    /// </summary>
    public required IReadOnlyList<byte> IntervalModules { get; init; }

    /// <summary>Nombre del parámetro en vivo con la velocidad.</summary>
    public required string SpeedParameter { get; init; }

    public required string EngineSpeedParameter { get; init; }

    public required string VoltageParameter { get; init; }

    public required string OdometerParameter { get; init; }

    /// <summary>Qué puede quedar sin leer y por qué, para que nadie lo dé por bueno; null si no falta nada que se sepa.</summary>
    public string? Unread { get; init; }

    /// <summary>
    /// Cómo empieza el bastidor de este modelo y qué letras lleva en las posiciones 7 y 8. Null en los BMW, a los que se reconoce por
    /// su electrónica.
    /// </summary>
    public (string Maker, string Type)? VinPattern { get; init; }

    /// <summary>Lleva filtro de partículas y se sabe leer cómo está.</summary>
    public bool ParticulateFilter { get; init; }

    /// <summary>Sus tablas son las de BMW y hay que generarlas; las de los demás van dentro del programa.</summary>
    public bool NeedsBmwData => Cable == CableKind.KDcan;

    public IReadOnlyList<ModuleInfo> Modules { get; }

    /// <summary>«320d E90».</summary>
    public string ShortName => $"{Version} {Chassis}";

    /// <summary>«BMW 320d E90».</summary>
    public string Name => $"{Make} {ShortName}";

    /// <summary>Datos del módulo; una dirección fuera del mapa se muestra como desconocida.</summary>
    public ModuleInfo Module(byte address) => _byAddress.TryGetValue(address, out var module)
        ? module
        : new ModuleInfo(address, $"{address:X2}", $"Módulo desconocido ({address:X2})", ModulePresence.Rare,
            NoWriteReason: "No se sabe qué módulo es.");

    /// <summary>Cómo habla cada centralita: en el Škoda, el motor contesta a la norma OBD-II y las demás a UDS.</summary>
    public DiagnosticProtocol ProtocolOf(byte address) =>
        Protocol == DiagnosticProtocol.Vag && address == EngineAddress ? DiagnosticProtocol.Obd : Protocol;

    /// <summary>
    /// Si ese bastidor puede ser de este modelo. Con un adaptador OBD contesta el motor de cualquier coche, y lo que se leyera de otro
    /// quedaría guardado como si fuera de este.
    /// </summary>
    public bool Accepts(string vin) => VinPattern is not var (maker, type)
        || (vin.Length == 17 && vin.StartsWith(maker, StringComparison.Ordinal)
            && string.CompareOrdinal(vin, 6, type, 0, type.Length) == 0);

    /// <summary>Lo que se le dice al usuario si el bastidor no es de este modelo.</summary>
    public string NotThisCar => $"El coche que contesta no es un {Make} {Version}: lo dice su bastidor. No se lee nada, para no mezclar " +
        "sus datos con los del tuyo.";

    /// <summary>Un código de avería como se escribe en cada sitio.</summary>
    public string FaultCode(byte address, int code) => FaultCode(ProtocolOf(address), code);

    /// <summary>
    /// Cuatro cifras hexadecimales en la serie E y seis en la F; «P0301» en OBD-II, y el número tal cual en el grupo Volkswagen, que es
    /// como lo enseñan sus herramientas.
    /// </summary>
    public static string FaultCode(DiagnosticProtocol protocol, int code) => protocol switch
    {
        DiagnosticProtocol.Uds => code.ToString("X6", CultureInfo.InvariantCulture),
        DiagnosticProtocol.Obd => ObdCode.Format(code),
        DiagnosticProtocol.Vag => code.ToString(CultureInfo.InvariantCulture),
        _ => code.ToString("X4", CultureInfo.InvariantCulture),
    };

    public static CarModel E90 { get; } = new(E90Modules.All)
    {
        Id = "e90",
        Make = "BMW",
        Version = "320d",
        Chassis = "E90",
        Year = "2009",
        Body = "Berlina",
        Cable = CableKind.KDcan,
        Protocol = DiagnosticProtocol.Kwp,
        EngineAddress = KwpRequests.EngineAddress,
        EngineName = "la DDE",
        Sentinels = [KwpRequests.EngineAddress, KwpRequests.GatewayAddress],
        VinAddress = KwpRequests.CasAddress,
        IntervalModules = [0x12, 0x29, 0x60, 0x78],
        ParticulateFilter = true,
        SpeedParameter = "OBD_PID0D_VehV_vSens",
        EngineSpeedParameter = "INMOT",
        VoltageParameter = "IUBAT2",
        OdometerParameter = "ISKME",
    };

    public static CarModel F31 { get; } = new(F31Modules.All)
    {
        Id = "f31",
        Make = "BMW",
        Version = "318d",
        Chassis = "F31",
        Year = "2015",
        Body = "Touring",
        Cable = CableKind.KDcan,
        Protocol = DiagnosticProtocol.Uds,
        EngineAddress = KwpRequests.EngineAddress,
        EngineName = "la DDE",
        Sentinels = [KwpRequests.EngineAddress, UdsRequests.GatewayAddress],
        VinAddress = UdsRequests.GatewayAddress,
        IntervalModules = [],
        ParticulateFilter = true,
        SpeedParameter = E90.SpeedParameter,
        EngineSpeedParameter = E90.EngineSpeedParameter,
        VoltageParameter = E90.VoltageParameter,
        OdometerParameter = E90.OdometerParameter,
    };

    public static CarModel Rapid { get; } = new(RapidModules.All)
    {
        Id = "rapid",
        Make = "Škoda",
        Version = "Rapid",
        Chassis = "1.2 TSI",
        Year = "2017",
        Body = "Cinco puertas",
        Cable = CableKind.Obd,
        Protocol = DiagnosticProtocol.Vag,
        EngineAddress = ObdRequests.EngineAddress,
        EngineName = "la centralita del motor",
        Sentinels = [ObdRequests.GatewayAddress],
        VinAddress = ObdRequests.EngineAddress,
        VinPattern = ("TMB", "NH"),
        IntervalModules = [],
        SpeedParameter = ObdValues.Speed,
        EngineSpeedParameter = ObdValues.EngineSpeed,
        VoltageParameter = ObdValues.Voltage,
        OdometerParameter = ObdValues.Odometer,
        Unread = "De las centralitas que no aparecen no se sabe si tu coche no las lleva o si no se pueden leer: que no salgan no quiere " +
            "decir que no tengan averías. Un Rapid anterior a 2016 lleva varias con un protocolo más antiguo (TP 2.0) que la aplicación " +
            "no conoce.",
    };

    public static IReadOnlyList<CarModel> All { get; } = [E90, F31, Rapid];

    /// <summary>Los que se leen con el mismo cable: enchufado en otro de ellos, se puede saber cuál es.</summary>
    public IEnumerable<CarModel> SameCable => All.Where(m => m.Cable == Cable);

    /// <summary>Null si no es ninguno de los que se conocen.</summary>
    public static CarModel? Find(string? id) => All.FirstOrDefault(m => m.Id == id);
}
