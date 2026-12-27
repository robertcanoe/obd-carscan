namespace ObdCarScan.Diagnostics.Sources;

/// <summary>Textos para los códigos de rechazo (<c>7F</c>). Los que se usan son los mismos en KWP2000 y en UDS.</summary>
public static class NegativeResponses
{
    public static string Describe(byte code) => code switch
    {
        0x11 or 0x12 or 0x31 => "No disponible en este módulo.",
        0x13 => "La centralita no entiende la petición (longitud).",
        0x21 => "La centralita está ocupada.",
        0x22 => "La centralita lo ha rechazado: no se cumplen las condiciones.",
        0x33 or 0x35 => "La centralita exige un acceso protegido.",
        0x78 => "La centralita tardó demasiado en contestar.",
        _ => $"La centralita lo ha rechazado (código 0x{code:X2}).",
    };
}
