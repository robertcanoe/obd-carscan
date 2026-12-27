using System.Globalization;
using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Vehicle;

/// <summary>Cómo se habla con las centralitas de un coche. El cable y la forma de los telegramas son los mismos.</summary>
public enum DiagnosticProtocol
{
    /// <summary>KWP2000 sobre D-CAN: la serie E desde 2007. Códigos de avería de dos bytes.</summary>
    Kwp,
    /// <summary>UDS (ISO 14229): la serie F. Códigos de avería de tres bytes.</summary>
    Uds,
}

/// <summary>
/// Un coche que la aplicación sabe leer: qué módulos puede llevar y cómo se les pregunta. Los dos llevan un motor N47 y muchos
/// de sus valores se llaman igual, pero sus centralitas son de generaciones distintas.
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

    /// <summary>«320d», la versión.</summary>
    public required string Version { get; init; }

    /// <summary>«E90», la generación.</summary>
    public required string Chassis { get; init; }

    /// <summary>«2009», para distinguirlos de un vistazo.</summary>
    public required string Year { get; init; }

    /// <summary>«Berlina» o «Touring».</summary>
    public required string Body { get; init; }

    public required DiagnosticProtocol Protocol { get; init; }

    /// <summary>La pasarela: por ella pasa la diagnosis hacia las demás.</summary>
    public required byte GatewayAddress { get; init; }

    /// <summary>La centralita a la que se le pide el bastidor.</summary>
    public required byte VinAddress { get; init; }

    /// <summary>
    /// Las que guardan los intervalos de servicio (F-41). Ninguna en la serie F: BMW cambió el formato, y no hay ninguna fuente
    /// con la que comprobar cómo se interpreta.
    /// </summary>
    public required IReadOnlyList<byte> IntervalModules { get; init; }

    public IReadOnlyList<ModuleInfo> Modules { get; }

    /// <summary>«320d E90».</summary>
    public string ShortName => $"{Version} {Chassis}";

    /// <summary>«BMW 320d E90».</summary>
    public string Name => $"BMW {ShortName}";

    /// <summary>Datos del módulo; una dirección fuera del mapa se muestra como desconocida.</summary>
    public ModuleInfo Module(byte address) => _byAddress.TryGetValue(address, out var module)
        ? module
        : new ModuleInfo(address, $"{address:X2}", $"Módulo desconocido ({address:X2})", ModulePresence.Rare,
            NoWriteReason: "No se sabe qué módulo es.");

    /// <summary>Un código de avería como lo escribe BMW: cuatro cifras en la serie E y seis en la F.</summary>
    public string FaultCode(int code) =>
        code.ToString(Protocol == DiagnosticProtocol.Uds ? "X6" : "X4", CultureInfo.InvariantCulture);

    public static CarModel E90 { get; } = new(E90Modules.All)
    {
        Id = "e90",
        Version = "320d",
        Chassis = "E90",
        Year = "2009",
        Body = "Berlina",
        Protocol = DiagnosticProtocol.Kwp,
        GatewayAddress = KwpRequests.GatewayAddress,
        VinAddress = KwpRequests.CasAddress,
        IntervalModules = [0x12, 0x29, 0x60, 0x78],
    };

    public static CarModel F31 { get; } = new(F31Modules.All)
    {
        Id = "f31",
        Version = "318d",
        Chassis = "F31",
        Year = "2015",
        Body = "Touring",
        Protocol = DiagnosticProtocol.Uds,
        GatewayAddress = UdsRequests.GatewayAddress,
        VinAddress = UdsRequests.GatewayAddress,
        IntervalModules = [],
    };

    public static IReadOnlyList<CarModel> All { get; } = [E90, F31];

    /// <summary>Null si no es ninguno de los que se conocen.</summary>
    public static CarModel? Find(string? id) => All.FirstOrDefault(m => m.Id == id);
}
