using System.Globalization;
using ObdCarScan.Engine;

namespace ObdCarScan.Service.Session;

/// <summary>El adaptador OBD con el que se está conectado, según lo que dice de sí mismo.</summary>
/// <param name="Name">Modelo y revisión, o null si no lo dice: los ELM327 no lo hacen.</param>
/// <param name="Warning">El fallo que el fabricante reconoce en los que son como este, o null.</param>
public sealed record AdapterView(string? Name, string Firmware, string? Serial, string? Warning)
{
    /// <summary>
    /// Aviso de OBD Solutions de noviembre de 2026: algunos OBDLink EX de la revisión 2.7.1, con un número de serie mayor que este,
    /// dejan de comunicar si el USB les da más de 5,10 V.
    /// </summary>
    private const long LastGoodSerial = 223_230_440_700;

    public const string KnownFault =
        "El fabricante reconoce un fallo en algunos OBDLink EX de esta revisión y con un número de serie como el de este: dejan de " +
        "comunicar si el USB del ordenador da más de 5,10 V. Si el coche deja de contestar con el contacto puesto, prueba en otro " +
        "ordenador y escribe a OBDLink antes de devolverlo.";

    public static AdapterView From(AdapterIdentity identity) =>
        new(identity.Device, identity.Firmware, identity.Serial, MayFail(identity) ? KnownFault : null);

    private static bool MayFail(AdapterIdentity identity) =>
        identity.Device is { } device && device.Contains("OBDLink EX", StringComparison.OrdinalIgnoreCase)
        && device.EndsWith("2.7.1", StringComparison.Ordinal)
        && long.TryParse(identity.Serial, NumberStyles.None, CultureInfo.InvariantCulture, out var serial) && serial > LastGoodSerial;
}
