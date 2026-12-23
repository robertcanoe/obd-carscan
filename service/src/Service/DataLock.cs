namespace ObdCarScan.Service;

/// <summary>Otra copia del programa ya usa estos datos.</summary>
public sealed class DataInUseException() : Exception(
    "OBD CarScan ya está abierto con estos datos. Usa la ventana que ya tienes o cierra antes el otro.");

/// <summary>
/// Un solo programa por base de datos: dos a la vez se pisarían, y el segundo daría por interrumpido lo que está haciendo
/// el primero.
/// </summary>
internal sealed class DataLock : IDisposable
{
    private readonly FileStream _file;

    public DataLock(string database)
    {
        try
        {
            // Compartir «nada» también vale entre procesos: en Linux, .NET lo hace con un bloqueo del fichero.
            _file = new FileStream(database + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException) when (File.Exists(database + ".lock"))
        {
            throw new DataInUseException();
        }
    }

    public void Dispose() => _file.Dispose();
}
