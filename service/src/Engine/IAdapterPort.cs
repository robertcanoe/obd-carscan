namespace ObdCarScan.Engine;

/// <summary>
/// El puerto serie de un adaptador OBD: el del sistema o el de uno simulado. Si el adaptador ya no está, las dos operaciones lanzan
/// una <see cref="IOException"/>.
/// </summary>
public interface IAdapterPort : IDisposable
{
    void Write(ReadOnlySpan<byte> data);

    /// <summary>Espera a que llegue algo.</summary>
    /// <returns>Cuántos bytes han llegado; 0 si no llega ninguno en ese tiempo.</returns>
    int Read(Span<byte> buffer, int timeoutMs);
}
