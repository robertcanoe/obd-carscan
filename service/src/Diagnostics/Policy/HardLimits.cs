using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Policy;

/// <summary>Clases de operación de la sección 7.1.</summary>
public enum OperationClass
{
    Read = 0,
    TemporaryActuation = 1,
    ServiceWrite = 2,
    Coding = 3,
}

public enum Addressing
{
    Physical,
    Functional,
}

/// <summary>
/// Límites escritos en el código. El fichero de reglas solo puede estrecharlos: aunque alguien añada
/// algo por error, no se envía (secciones 7.5 y 9.3).
/// </summary>
public static class HardLimits
{
    /// <summary>
    /// Las únicas direcciones en las que se puede llegar a escribir: motor, bomba de combustible, cambio, teléfono, techo,
    /// radio y climatización. Las demás son de seguridad, hacen de pasarela, son delicadas o no se ha comprobado cómo se
    /// borran; el motivo de cada una está en su <see cref="Modules.ModuleInfo"/>. En un serie F no se escribe en ninguna.
    /// </summary>
    public static IReadOnlySet<byte> Writable { get; } = new HashSet<byte> { 0x12, 0x17, 0x18, 0x55, 0x56, 0x63, 0x78 };

    /// <summary>
    /// De ellas, las de confort: si algo saliera mal, el coche seguiría circulando igual. El primer borrado en un coche se
    /// hace en una de estas.
    /// </summary>
    public static IReadOnlySet<byte> Comfort { get; } = new HashSet<byte> { 0x55, 0x56, 0x63, 0x78 };

    /// <summary>
    /// La clase de las únicas peticiones que la aplicación sabe construir, o null. De la serie F solo hay lecturas: no se reconoce
    /// ninguna otra, tampoco la de borrar averías.
    /// </summary>
    public static OperationClass? Shape(ReadOnlySpan<byte> request) => request switch
    {
        [0x1A, 0x80] => OperationClass.Read,
        [0x18, 0x02, 0xFF, 0xFF] => OperationClass.Read,
        [0x22, 0x20, 0x00] or [0x22, 0x10, 0x01] or [0x22, 0x10, 0x10] => OperationClass.Read,
        [0x17, _, _] => OperationClass.Read,
        [0x22, 0xF1, 0x50 or 0x90 or 0x01] or [0x19, 0x02, 0x0C] => OperationClass.Read,
        [0x19, 0x04 or 0x06, _, _, _, 0xFF] => OperationClass.Read,
        [0x22, var high, _] when UdsRequests.IsMeasurement(high) => OperationClass.Read,
        [0x2C, 0x10, .. var ids] when ids.Length % 2 == 0 && ids.Length <= 48 => OperationClass.Read,
        [0x14, 0xFF, 0xFF] => OperationClass.ServiceWrite,
        _ => null,
    };

    /// <summary>Trabajos de los SGBD que no existen en la aplicación (sección 7.5).</summary>
    public static bool IsProhibitedJob(string job, IEnumerable<string>? arguments = null)
    {
        var name = job.Trim().ToUpperInvariant();
        var words = name.Split('_');
        if (name.StartsWith("FLASH_", StringComparison.Ordinal)
            || name is "SPEICHER_SCHREIBEN" or "AIF_SCHREIBEN" or "C_FG_SCHREIBEN" or "STEUERN_FAHRGESTELLNUMMER"
                or "GWSZ_RESET" or "TEL_ROH" or "SDIAG" or "FS_LOESCHEN_FUNKTIONAL"
            || name.Contains("EWS", StringComparison.Ordinal) || name.Contains("ISN", StringComparison.Ordinal)
            || name.Contains("SCHLUESSEL", StringComparison.Ordinal) || name.Contains("AUTHENT", StringComparison.Ordinal)
            || name.Contains("NORMALER_DATENVERKEHR", StringComparison.Ordinal)
            || name.Contains("ENERGIESPARMODE", StringComparison.Ordinal)
            || name.Contains("SLEEP_MODE", StringComparison.Ordinal)
            || name.Contains("MOST_CAN_GATEWAY_DISABLE", StringComparison.Ordinal)
            || name.EndsWith("_OHNE_EKS", StringComparison.Ordinal)
            || words.Any(w => w is "STA" or "DRV" or "MRV"))
        {
            return true;
        }

        return arguments is not null && arguments.Any(a =>
            a.Trim().ToUpperInvariant() is var arg
            && (arg is "STA" or "DRV" or "MRV" || arg.EndsWith("_OHNE_EKS", StringComparison.Ordinal)));
    }
}
