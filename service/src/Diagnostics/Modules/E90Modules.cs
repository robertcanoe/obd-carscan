namespace ObdCarScan.Diagnostics.Modules;

/// <summary>Los módulos del 320d E90.</summary>
internal static class E90Modules
{
    private const string Safety = "Es un sistema de seguridad o el inmovilizador.";
    private const string Unchecked = "No se ha comprobado cómo se borra.";

    public static IReadOnlyList<ModuleInfo> All { get; } =
    [
        new(0x00, "JBE", "Caja de conexiones y pasarela", ModulePresence.Always,
            NoWriteReason: "Es la pasarela hacia los demás módulos: si fallara, no se llegaría a ninguno."),
        new(0x01, "Airbag", "Airbag (MRS/ACSM)", ModulePresence.Always, SafetyProtected: true, Safety),
        new(0x12, "DDE", "Electrónica del motor", ModulePresence.Always),
        new(0x16, "AFS", "Dirección activa", ModulePresence.Rare, SafetyProtected: true, Safety),
        new(0x17, "EKPS", "Bomba de combustible", ModulePresence.Optional),
        new(0x18, "EGS", "Cambio automático", ModulePresence.Optional),
        new(0x19, "VGSG", "Caja transfer (tracción total)", ModulePresence.Rare, SafetyProtected: true, Safety),
        new(0x1C, "LDM", "Control de crucero activo", ModulePresence.Rare, SafetyProtected: true, Safety),
        new(0x20, "RDC", "Presión de los neumáticos", ModulePresence.Rare,
            NoWriteReason: Unchecked),
        new(0x29, "DSC", "Estabilidad y frenos", ModulePresence.Always, SafetyProtected: true, Safety),
        new(0x30, "EPS", "Dirección asistida", ModulePresence.Optional, SafetyProtected: true, Safety),
        new(0x40, "CAS", "Acceso y arranque", ModulePresence.Always, SafetyProtected: true, Safety),
        new(0x54, "SDARS", "Radio por satélite", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x55, "ULF", "Teléfono", ModulePresence.Optional),
        new(0x56, "RLS/FZD", "Sensor de lluvia o módulo de techo", ModulePresence.Optional),
        new(0x5E, "GWS", "Palanca electrónica del cambio", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x60, "KOMBI", "Cuadro de instrumentos", ModulePresence.Always,
            NoWriteReason: "Da los avisos de seguridad y guarda el kilometraje."),
        new(0x62, "Radio 62", "Radio y navegación (pasarela)", ModulePresence.Optional,
            NoWriteReason: "Los datos de BMW de sus variantes no describen cómo borrar todas las averías."),
        new(0x63, "Radio 63", "Radio y navegación", ModulePresence.Optional),
        new(0x64, "PDC", "Ayuda al aparcamiento", ModulePresence.Optional,
            NoWriteReason: "Los datos de BMW de su variante no describen cómo borrar todas las averías."),
        new(0x69, "FAH", "Asiento trasero izquierdo", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x6A, "BFH", "Asiento trasero derecho", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x6D, "FAS", "Asiento del conductor", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x6E, "BFS", "Asiento del acompañante", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x72, "FRM", "Luces y elevalunas", ModulePresence.Always,
            NoWriteReason: "BMW reconoce que puede quedar averiado durante una diagnosis (boletín SIB 01 20 16)."),
        new(0x73, "CID", "Pantalla central", ModulePresence.Rare, NoWriteReason: Unchecked),
        new(0x78, "IHKA", "Climatización", ModulePresence.Optional),
    ];
}
