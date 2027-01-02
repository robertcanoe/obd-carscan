namespace ObdCarScan.Diagnostics.Modules;

/// <summary>
/// Los módulos del Škoda Rapid con la electrónica que lleva desde el año-modelo 2016, con el número que les da el grupo Volkswagen.
/// Cuáles puede llevar, según escaneos publicados de un Rapid de 2020 y de un Fabia de 2015 con este mismo motor y la misma pasarela;
/// los identificadores CAN, según una lista pública. «Siempre» se queda para los que salen en los dos y no dependen del equipamiento.
/// En ninguno se escribe.
/// </summary>
/// <remarks>
/// No se ha encontrado ningún escaneo publicado de un Rapid de 2017 con este motor: cuáles contestan en el de verdad solo se sabrá al
/// conectarlo. Por eso se pregunta también por los que solo salen en coches anteriores.
/// </remarks>
internal static class RapidModules
{
    private const string ReadOnlyCar = "En este coche la aplicación solo sabe leer.";

    public static IReadOnlyList<ModuleInfo> All { get; } =
    [
        Module(0x01, 0x7E0, "Motor", "Electrónica del motor", ModulePresence.Always),
        Module(0x02, 0x7E1, "DSG", "Cambio automático (DSG)"),
        Module(0x03, 0x713, "ABS", "Frenos y estabilidad", ModulePresence.Always, safety: true),
        Module(0x05, 0x732, "KESSY", "Acceso y arranque sin llave", safety: true),
        Module(0x08, 0x746, "Clima", "Climatización"),
        Module(0x09, 0x70E, "BCM", "Electrónica central: luces, ventanillas y confort", ModulePresence.Always),
        Module(0x10, 0x70A, "Aparcamiento", "Ayuda al aparcamiento"),
        Module(0x13, 0x757, "Radar", "Radar delantero", safety: true),
        Module(0x15, 0x715, "Airbag", "Airbag y cinturones", ModulePresence.Always, safety: true),
        Module(0x16, 0x70C, "Columna", "Mandos de la columna de dirección", safety: true),
        Module(0x17, 0x714, "Cuadro", "Cuadro de instrumentos", ModulePresence.Always),
        Module(0x19, 0x710, "Pasarela", "Pasarela de diagnosis", ModulePresence.Always),
        Module(0x25, 0x711, "Inmovilizador", "Inmovilizador y llaves", safety: true),
        Module(0x2B, 0x731, "Bloqueo", "Bloqueo de la columna de dirección", safety: true),
        Module(0x44, 0x712, "Dirección", "Dirección asistida", ModulePresence.Always, safety: true),
        Module(0x55, 0x754, "Faros", "Regulación de los faros"),
        Module(0x56, 0x718, "Radio", "Radio"),
        Module(0x5F, 0x773, "Multimedia", "Radio con pantalla y navegación"),
        Module(0x69, 0x747, "Remolque", "Módulo de remolque"),
        Module(0x6C, 0x769, "Cámara", "Cámara trasera"),
        Module(0x75, 0x767, "Llamada", "Llamada de emergencia y servicios en línea", safety: true),
        Module(0x77, 0x76B, "Teléfono", "Teléfono"),
    ];

    private static ModuleInfo Module(
        byte address, ushort can, string shortName, string name, ModulePresence presence = ModulePresence.Optional,
        bool safety = false) => new(address, shortName, name, presence, safety, ReadOnlyCar) { CanId = can };
}
