namespace ObdCarScan.Diagnostics.Modules;

/// <summary>Con qué certeza lleva el coche un módulo.</summary>
public enum ModulePresence
{
    /// <summary>Lo llevan todos: si no contesta, se dice.</summary>
    Always,
    /// <summary>Depende del equipamiento: si no contesta a la búsqueda general, se le pregunta una vez.</summary>
    Optional,
    /// <summary>Poco habitual: solo aparece si contesta a la búsqueda general.</summary>
    Rare,
}

/// <summary>Un módulo del mapa de un coche.</summary>
/// <param name="Address">Su número: en BMW, el de sus tablas de asignación; en el grupo Volkswagen, el de sus herramientas.</param>
/// <param name="SafetyProtected">Seguridad o inmovilizador.</param>
/// <param name="NoWriteReason">Por qué la aplicación no escribe en él; null si puede llegar a hacerlo.</param>
public sealed record ModuleInfo(
    byte Address, string ShortName, string Name, ModulePresence Presence, bool SafetyProtected = false,
    string? NoWriteReason = null)
{
    public bool Core => Presence == ModulePresence.Always;

    /// <summary>
    /// Identificador CAN con el que se le pregunta por un adaptador OBD. En BMW no hace falta: el cable lo saca de la dirección.
    /// </summary>
    public ushort? CanId { get; init; }

    /// <summary>
    /// Con cuál contesta: ocho más en el motor y el cambio, como manda la norma OBD-II, y <c>6A</c> más en las demás centralitas del
    /// grupo Volkswagen.
    /// </summary>
    public ushort? AnswerCanId => CanId is { } id ? (ushort)(id + (id is >= 0x7E0 and <= 0x7E7 ? 0x08 : 0x6A)) : null;
}
