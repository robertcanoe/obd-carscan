namespace ObdCarScan.Service.Session;

/// <summary>Estados de la sección 6.4; «ocupado» se indica aparte con <c>Busy</c>.</summary>
public enum ConnectionState
{
    /// <summary>Sin cable: no hay puerto abierto.</summary>
    NoCable,
    /// <summary>Puerto abierto; todavía no ha contestado nadie.</summary>
    CableReady,
    /// <summary>El coche no contesta (contacto quitado o cable fuera del coche).</summary>
    CarSilent,
    /// <summary>Al menos una centralita ha contestado.</summary>
    Connected,
}

/// <param name="Moving">La última velocidad leída es mayor que cero: modo de conducción (T-308).</param>
public sealed record SessionSnapshot(
    ConnectionState State,
    bool Busy,
    string? Activity,
    string? Port,
    bool WantsConnection,
    string? Problem,
    DateTimeOffset Since,
    double? Voltage,
    DateTimeOffset? VoltageAt,
    double? Speed,
    DateTimeOffset? SpeedAt,
    bool Moving,
    IReadOnlyList<int> Modules,
    bool Simulated,
    DateTimeOffset? NextRetryAt);
