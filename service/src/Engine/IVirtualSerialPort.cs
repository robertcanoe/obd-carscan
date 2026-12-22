namespace ObdCarScan.Engine;

/// <summary>
/// Un puerto serie que no es el del sistema (el simulador). EdiabasLib lo usa exactamente como al
/// cable: escribe el telegrama, lee su eco y después la respuesta.
/// </summary>
public interface IVirtualSerialPort
{
    bool Open();

    void Close();

    /// <summary>
    /// Velocidad, paridad y líneas de control. Devuelve false si el cable ya no está: en un puerto de verdad también falla.
    /// </summary>
    bool Configure();

    /// <summary>Envía bytes al cable. Devuelve false si el cable ya no está.</summary>
    bool Write(ReadOnlySpan<byte> data);

    /// <summary>
    /// Espera <paramref name="buffer"/> completo: como mucho <paramref name="timeoutMs"/> hasta el
    /// primer byte y <paramref name="interByteTimeoutMs"/> entre bytes. Devuelve false si no llega.
    /// </summary>
    bool Read(Span<byte> buffer, int timeoutMs, int interByteTimeoutMs);

    void DiscardInput();
}
