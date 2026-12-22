namespace ObdCarScan.Diagnostics.Protocol;

/// <summary>
/// La respuesta no cuadra con lo que se esperaba. Quien la reciba muestra los bytes en bruto: nunca
/// un dato parcial ni aproximado.
/// </summary>
public sealed class DecodeException(string message) : Exception(message);
