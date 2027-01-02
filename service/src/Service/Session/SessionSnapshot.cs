namespace ObdCarScan.Service.Session;

/// <summary>Estados de la sección 6.4; «ocupado» se indica aparte con <c>Busy</c>.</summary>
public enum ConnectionState
{
    /// <summary>Sin cable: no hay puerto que abrir.</summary>
    NoCable,
    /// <summary>El cable está en el USB, pero no se puede abrir: lo usa otro programa o falta permiso.</summary>
    CableBlocked,
    /// <summary>El cable está en el USB, pero todavía no ha llegado nada del coche.</summary>
    CableReady,
    /// <summary>El coche no contesta (contacto quitado o cable fuera del coche).</summary>
    CarSilent,
    /// <summary>Al menos una centralita ha contestado.</summary>
    Connected,
}

/// <summary>Lo que se sabe del movimiento del coche.</summary>
public enum Motion
{
    /// <summary>La electrónica del motor no ha dado la velocidad, o hace demasiado que la dio.</summary>
    Unknown,
    /// <summary>Acaba de decir 0 km/h.</summary>
    Stationary,
    Moving,
}

/// <param name="Moving">La última velocidad leída es mayor que cero: modo de conducción (T-308).</param>
/// <param name="LowVoltage">La batería está por debajo de 12,0 V.</param>
/// <param name="Paused">El coche no contesta desde hace rato y se ha dejado de preguntarle.</param>
/// <param name="Adapter">El adaptador OBD abierto; null sin él o con el cable K+DCAN, que no dice nada de sí mismo.</param>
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
    bool LowVoltage,
    double? Speed,
    DateTimeOffset? SpeedAt,
    bool Moving,
    IReadOnlyList<int> Modules,
    bool Simulated,
    DateTimeOffset? NextRetryAt,
    bool Paused,
    AdapterView? Adapter = null);
