using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Service.Ports;

/// <param name="Level">ok, info, warning o error.</param>
public sealed record PortAdvice(string Level, string Text, string? Command = null);

/// <summary>Otro programa que tiene abierto el puerto.</summary>
public sealed record PortUser(int ProcessId, string Name);

/// <param name="Revision">La revisión que declara el chip, por ejemplo «6.00».</param>
/// <param name="Users">Los demás programas que lo tienen abierto, hasta donde se puede ver sin ser administrador.</param>
public sealed record PortInfo(
    string Path, string? StablePath, string Chip, string? UsbId, string? Revision, string? Product, string? Serial,
    string? Driver, int? LatencyMs, bool Accessible, IReadOnlyList<PortUser> Users, IReadOnlyList<PortAdvice> Advice)
{
    /// <summary>El nombre que no cambia al enchufarlo en otro momento; si no lo hay, el del sistema.</summary>
    public string BestPath => StablePath ?? Path;

    /// <summary>Se identifica como un chip de FTDI. No quiere decir que sea auténtico.</summary>
    public bool SaysFtdi => UsbId?.StartsWith("0403:", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Se identifica como un adaptador OBDLink. También lleva un chip de FTDI, pero no es un cable K+DCAN.</summary>
    public bool SaysObdLink => UsbChip.IsObdLink(Product);

    /// <summary>Si parece lo que hace falta para un coche.</summary>
    public bool Suits(CableKind kind) => kind == CableKind.Obd ? SaysObdLink : SaysFtdi && !SaysObdLink;

    public bool Is(string path) => path == Path || path == StablePath;
}

public sealed record PortReport(IReadOnlyList<PortInfo> Ports, IReadOnlyList<PortAdvice> System);

/// <summary>Lo que se puede saber de los puertos serie del ordenador.</summary>
public interface IPortScanner
{
    PortReport Scan();

    /// <summary>Por qué no conviene abrir el puerto ahora, o null si no se ve ningún motivo.</summary>
    /// <param name="kind">Qué se esperaba encontrar en él, para llamarlo por su nombre.</param>
    string? WhyNotYet(string port, CableKind kind);

    /// <summary>Por qué no se ha podido abrir, después de haberlo intentado.</summary>
    string WhyItFailed(string port, CableKind kind);
}
