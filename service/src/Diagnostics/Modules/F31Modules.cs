namespace ObdCarScan.Diagnostics.Modules;

/// <summary>
/// Los módulos del 318d Touring F31. Direcciones y siglas de las tablas de BMW para la serie F; «siempre» se queda para los que
/// lleva cualquier serie 3 de esa generación. En ninguno se escribe.
/// </summary>
internal static class F31Modules
{
    private const string ReadOnlyCar = "En este coche la aplicación solo sabe leer.";

    public static IReadOnlyList<ModuleInfo> All { get; } =
    [
        Module(0x01, "ACSM", "Airbag y cinturones", ModulePresence.Always, safety: true),
        Module(0x06, "TRSVC", "Cámaras exteriores", ModulePresence.Rare),
        Module(0x0D, "HKFM", "Portón trasero", ModulePresence.Optional),
        Module(0x10, "ZGW", "Pasarela central", ModulePresence.Always),
        Module(0x12, "DDE", "Electrónica del motor", ModulePresence.Always),
        Module(0x16, "ASA", "Dirección activa", ModulePresence.Rare, safety: true),
        Module(0x17, "EKPS", "Bomba de combustible", ModulePresence.Rare),
        Module(0x18, "EGS", "Cambio automático", ModulePresence.Optional),
        Module(0x19, "VTG", "Caja transfer (tracción total)", ModulePresence.Rare, safety: true),
        Module(0x1C, "ICM", "Gestión integrada del chasis", ModulePresence.Optional, safety: true),
        Module(0x20, "RDC", "Presión de los neumáticos", ModulePresence.Rare),
        Module(0x21, "FRR", "Radar delantero", ModulePresence.Rare, safety: true),
        Module(0x29, "DSC", "Estabilidad y frenos", ModulePresence.Always, safety: true),
        Module(0x2C, "PMA", "Asistente de aparcamiento", ModulePresence.Rare),
        Module(0x30, "EPS", "Dirección asistida", ModulePresence.Optional, safety: true),
        Module(0x35, "TBX", "Panel táctil del mando", ModulePresence.Rare),
        Module(0x36, "Teléfono", "Teléfono y multimedia (Combox)", ModulePresence.Rare),
        Module(0x37, "AMP", "Amplificador de audio", ModulePresence.Rare),
        Module(0x3D, "HUD", "Proyección en el parabrisas", ModulePresence.Rare),
        Module(0x40, "FEM", "Electrónica delantera: acceso, arranque y luces", ModulePresence.Always, safety: true),
        Module(0x43, "Faro izq.", "Faro izquierdo", ModulePresence.Rare),
        Module(0x44, "Faro der.", "Faro derecho", ModulePresence.Rare),
        Module(0x48, "VSW", "Selector de vídeo", ModulePresence.Rare),
        Module(0x4B, "TV", "Televisión", ModulePresence.Rare),
        Module(0x50, "SINE", "Sirena de la alarma", ModulePresence.Rare),
        Module(0x56, "FZD", "Módulo de techo", ModulePresence.Optional),
        Module(0x5D, "KAFAS", "Cámara de asistencia", ModulePresence.Rare, safety: true),
        Module(0x5E, "GWS", "Palanca del cambio", ModulePresence.Rare),
        Module(0x5F, "FLA", "Asistente de luces largas", ModulePresence.Rare),
        Module(0x60, "KOMBI", "Cuadro de instrumentos", ModulePresence.Always),
        Module(0x61, "Telemática", "Llamada de emergencia y telemática", ModulePresence.Rare),
        Module(0x63, "Radio", "Radio y navegación", ModulePresence.Optional),
        Module(0x64, "PDC", "Ayuda al aparcamiento", ModulePresence.Rare),
        Module(0x67, "ZBE", "Mando iDrive", ModulePresence.Rare),
        Module(0x6B, "HKL", "Portón eléctrico", ModulePresence.Rare),
        Module(0x6D, "SMFA", "Asiento del conductor", ModulePresence.Rare),
        Module(0x6E, "SMBF", "Asiento del acompañante", ModulePresence.Rare),
        Module(0x71, "AHM", "Módulo de remolque", ModulePresence.Rare),
        Module(0x72, "REM", "Electrónica trasera: luces, portón y calefacción de asientos", ModulePresence.Always),
        Module(0x73, "CID", "Pantalla central", ModulePresence.Optional),
        Module(0x76, "VDC", "Amortiguación variable", ModulePresence.Rare, safety: true),
        Module(0x78, "IHKA", "Climatización", ModulePresence.Optional),
    ];

    private static ModuleInfo Module(
        byte address, string shortName, string name, ModulePresence presence, bool safety = false) =>
        new(address, shortName, name, presence, safety, ReadOnlyCar);
}
