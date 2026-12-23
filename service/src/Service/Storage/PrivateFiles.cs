using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics;

namespace ObdCarScan.Service.Storage;

/// <summary>
/// Los datos llevan el bastidor y el historial del coche: solo los puede leer quien usa la aplicación. En Windows la
/// carpeta de datos ya es privada del usuario.
/// </summary>
internal static class PrivateFiles
{
    private const UnixFileMode FolderMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode FileMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>
    /// Crea la carpeta si falta. A una que ya existía solo se le cambian los permisos si es la de la aplicación: otra podría
    /// tener más cosas dentro.
    /// </summary>
    public static void CreateFolder(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(path);
            return;
        }

        if (!Directory.Exists(path))
        {
            Directory.CreateDirectory(path, FolderMode);
        }
        else if (Path.GetFullPath(path) == Path.GetFullPath(DataPaths.DefaultDirectory()))
        {
            File.SetUnixFileMode(path, FolderMode);
        }
    }

    /// <summary>Crea el fichero vacío si falta; SQLite lo rellena y da a los que lo acompañan los mismos permisos.</summary>
    public static void Create(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        if (File.Exists(path))
        {
            File.SetUnixFileMode(path, FileMode);
            return;
        }

        using var created = new FileStream(path, new FileStreamOptions
        {
            Mode = System.IO.FileMode.CreateNew,
            Access = FileAccess.Write,
            UnixCreateMode = FileMode,
        });
    }

    /// <summary>
    /// Una copia entera de la base de datos en un fichero nuevo. Si no se puede terminar no queda a medias: con su nombre, parecería
    /// una copia de la que fiarse.
    /// </summary>
    public static void CopyDatabase(SqliteConnection connection, string path)
    {
        // SQLite respeta los permisos de un fichero vacío que ya exista.
        Create(path);
        try
        {
            connection.Execute("VACUUM INTO $path", ("$path", path));
        }
        catch (SqliteException)
        {
            DeleteDatabase(path);
            throw;
        }
    }

    /// <summary>Borra una base de datos y los ficheros que la acompañan.</summary>
    public static void DeleteDatabase(string path)
    {
        foreach (var file in new[] { path, path + "-wal", path + "-shm", path + "-journal" })
        {
            File.Delete(file);
        }
    }

    /// <summary>Si algo ha fallado porque no queda sitio en el disco.</summary>
    public static bool IsDiskFull(Exception error) => error switch
    {
        // SQLITE_FULL.
        SqliteException { SqliteErrorCode: 13 } => true,
        // ENOSPC en Linux y ERROR_DISK_FULL en Windows.
        IOException { HResult: 28 or unchecked((int)0x80070070) } => true,
        _ => false,
    };
}
