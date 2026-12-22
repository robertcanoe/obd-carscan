namespace ObdCarScan.Diagnostics.Modules;

/// <summary>Un módulo del mapa del E90 (sección 2.3 del roadmap).</summary>
/// <param name="Core">Lo lleva todo E90: si no contesta se indica; los demás simplemente no aparecen.</param>
/// <param name="SafetyProtected">Seguridad o inmovilizador: la aplicación nunca escribe en él.</param>
public sealed record ModuleInfo(byte Address, string ShortName, string Name, bool Core, bool SafetyProtected);

public static class E90Modules
{
    public static IReadOnlyList<ModuleInfo> All { get; } =
    [
        new(0x00, "JBE", "Caja de conexiones y pasarela", Core: true, SafetyProtected: false),
        new(0x01, "Airbag", "Airbag (MRS/ACSM)", Core: true, SafetyProtected: true),
        new(0x12, "DDE", "Electrónica del motor", Core: true, SafetyProtected: false),
        new(0x17, "EKPS", "Bomba de combustible", Core: false, SafetyProtected: false),
        new(0x18, "EGS", "Cambio automático", Core: false, SafetyProtected: false),
        new(0x29, "DSC", "Estabilidad y frenos", Core: true, SafetyProtected: true),
        new(0x30, "EPS", "Dirección asistida", Core: false, SafetyProtected: true),
        new(0x40, "CAS", "Acceso y arranque", Core: true, SafetyProtected: true),
        new(0x55, "ULF", "Teléfono", Core: false, SafetyProtected: false),
        new(0x56, "RLS/FZD", "Sensor de lluvia o módulo de techo", Core: false, SafetyProtected: false),
        new(0x60, "KOMBI", "Cuadro de instrumentos", Core: true, SafetyProtected: false),
        new(0x62, "Radio 62", "Radio y navegación", Core: false, SafetyProtected: false),
        new(0x63, "Radio 63", "Radio y navegación", Core: false, SafetyProtected: false),
        new(0x64, "PDC", "Ayuda al aparcamiento", Core: false, SafetyProtected: false),
        new(0x72, "FRM", "Luces y elevalunas", Core: true, SafetyProtected: false),
        new(0x78, "IHKA", "Climatización", Core: false, SafetyProtected: false),
    ];

    private static readonly Dictionary<byte, ModuleInfo> ByAddress = All.ToDictionary(m => m.Address);

    /// <summary>Datos del módulo; una dirección fuera del mapa se muestra como desconocida.</summary>
    public static ModuleInfo Find(byte address) =>
        ByAddress.TryGetValue(address, out var module)
            ? module
            : new ModuleInfo(address, $"{address:X2}", $"Módulo desconocido ({address:X2})", Core: false, SafetyProtected: false);
}
