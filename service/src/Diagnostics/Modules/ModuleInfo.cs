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

/// <summary>Un módulo del mapa de un coche, según las tablas de asignación de BMW.</summary>
/// <param name="SafetyProtected">Seguridad o inmovilizador.</param>
/// <param name="NoWriteReason">Por qué la aplicación no escribe en él; null si puede llegar a hacerlo.</param>
public sealed record ModuleInfo(
    byte Address, string ShortName, string Name, ModulePresence Presence, bool SafetyProtected = false,
    string? NoWriteReason = null)
{
    public bool Core => Presence == ModulePresence.Always;
}
