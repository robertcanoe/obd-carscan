using System.Globalization;
using Microsoft.Data.Sqlite;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Settings;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Backup;

/// <summary>Lo que se ha subido no es una copia que se pueda restaurar.</summary>
public sealed class BackupException(string message) : Exception(message);

/// <param name="PreviousCopy">Dónde han quedado los datos que había antes de restaurar.</param>
public sealed record RestoreSummary(int Scans, int Entries, int Reminders, int Recordings, string PreviousCopy);

/// <summary>Una copia que ha guardado la aplicación sola, antes de restaurar otra o de actualizar los datos.</summary>
public sealed record AutomaticCopy(string Name, DateTimeOffset At, long Bytes);

/// <param name="Folder">Dónde están los datos en este ordenador.</param>
/// <param name="LastCopyAt">Cuándo se descargó, o se restauró, la última copia; null si nunca.</param>
/// <param name="ScansSince">Escaneos que no están en ella.</param>
/// <param name="EntriesSince">Entradas del libro que no están en ella.</param>
public sealed record BackupStatus(
    string Folder, DateTimeOffset? LastCopyAt, int ScansSince, int EntriesSince, IReadOnlyList<AutomaticCopy> Automatic);

/// <summary>Copia y restauración de la base de datos completa (T-702).</summary>
/// <remarks>
/// Restaurar no copia el fichero subido: crea una base vacía con el esquema propio e importa en ella las filas de
/// las tablas conocidas. Así no entra nada ajeno (disparadores, vistas), valen las copias de versiones anteriores
/// y las comprobaciones en el coche, de las que dependen las escrituras, se quedan como estaban.
/// </remarks>
public sealed class BackupService(Database database, TimeProvider time)
{
    public const long MaximumBytes = 1L << 30;

    /// <summary>Cómo se apuntan en el registro, de donde sale cuándo se hizo la última copia.</summary>
    public const string Exported = "copia exportada";
    public const string Restored = "copia restaurada";

    private const string BeforeRestoring = "antes-de-restaurar-";

    private const string NotABackup = "El fichero no es una copia de OBD CarScan.";

    private const string NoRoom = "No queda sitio en el disco. No se ha cambiado nada: libera espacio y vuelve a intentarlo.";

    /// <summary>Las tablas propias, en un orden que respeta las referencias entre ellas.</summary>
    private static readonly string[] Tables =
    [
        "vehicle", "module", "scan", "scan_module", "fault", "maintenance_entry", "reminder", "recording", "channel",
        "sample", "marker", "panel", "threshold", "setting", "cable_check", "operation_event", "telegram", "audit",
    ];

    /// <summary>
    /// Lo comprobado en el coche no viaja en una copia: no se da por bueno en otro equipo. El cable y el coche elegidos tampoco: son
    /// de este ordenador.
    /// </summary>
    private static readonly string[] OnlyHere =
        [
            .. Milestones.SettingKeys, CatalogService.SettingKey, SerialCableFactory.SettingKey, SerialCableFactory.AdapterSettingKey,
            CarSelection.SettingKey,
        ];

    private static readonly string[] Required = ["vehicle", "scan", "scan_module", "fault", "setting", "audit"];

    private string Folder => Path.GetDirectoryName(Path.GetFullPath(database.Path))!;

    /// <summary>Si los datos están a salvo en otro sitio, hasta donde se puede saber.</summary>
    public BackupStatus Status() => database.Read(c =>
    {
        var last = c.Query("SELECT MAX(at) FROM audit WHERE kind IN ($exported, $restored)", r => r.TextOrNull(0),
            ("$exported", Exported), ("$restored", Restored)).Single();
        int Since(string table, string column) => (int)c.Query(
            $"SELECT COUNT(*) FROM {table} WHERE $last IS NULL OR {column} > $last", r => r.GetInt64(0), ("$last", last)).Single();
        return new BackupStatus(Folder, last is null ? null : DateTimeOffset.Parse(last, CultureInfo.InvariantCulture),
            Since("scan", "started_at"), Since("maintenance_entry", "created_at"),
            [.. new DirectoryInfo(Folder).EnumerateFiles("antes-de-*.sqlite")
                .Where(f => f.Name.StartsWith(BeforeRestoring, StringComparison.Ordinal) || f.Name.StartsWith(Database.BeforeUpgrade, StringComparison.Ordinal))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Select(f => new AutomaticCopy(f.Name, f.LastWriteTimeUtc, f.Length))]);
    });

    /// <summary>Una copia coherente en un fichero temporal, que se borra al cerrar lo que se devuelve.</summary>
    /// <exception cref="BackupException">No queda sitio para hacerla.</exception>
    public Stream Export()
    {
        var path = TemporaryPath("copia");
        Copy(path);

        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous);
    }

    /// <summary>Sustituye los datos por los de la copia. Antes guarda los actuales junto a la base de datos.</summary>
    public async Task<RestoreSummary> Restore(Stream upload, CancellationToken cancel)
    {
        var uploaded = TemporaryPath("subida");
        var rebuilt = TemporaryPath("reconstruida");
        try
        {
            await Save(upload, uploaded, cancel);
            Check(uploaded, database.Origin);
            var summary = Rebuild(uploaded, rebuilt);
            var previous = Path.Combine(Folder, $"{BeforeRestoring}{time.GetLocalNow():yyyyMMdd-HHmmss-fff}.sqlite");
            Copy(previous);
            using (var source = OpenAlone(rebuilt, SqliteOpenMode.ReadWrite))
            using (var destination = database.Open())
            {
                source.BackupDatabase(destination);
            }

            return summary with { PreviousCopy = previous };
        }
        catch (Exception e) when (PrivateFiles.IsDiskFull(e))
        {
            throw new BackupException(NoRoom);
        }
        finally
        {
            PrivateFiles.DeleteDatabase(uploaded);
            PrivateFiles.DeleteDatabase(rebuilt);
        }
    }

    private void Copy(string path)
    {
        using var connection = database.Open();
        try
        {
            PrivateFiles.CopyDatabase(connection, path);
        }
        catch (SqliteException e) when (PrivateFiles.IsDiskFull(e))
        {
            throw new BackupException(NoRoom);
        }
    }

    private static async Task Save(Stream upload, string path, CancellationToken cancel)
    {
        PrivateFiles.Create(path);
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await upload.ReadAsync(buffer, cancel)) > 0)
        {
            if ((total += read) > MaximumBytes)
            {
                throw new BackupException("El fichero es demasiado grande.");
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancel);
        }
    }

    /// <param name="expected">Solo se restaura en el mismo modo en el que se hizo la copia.</param>
    private static void Check(string path, DataOrigin expected)
    {
        var header = new byte[16];
        using (var file = File.OpenRead(path))
        {
            if (file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length
                || !header.AsSpan().SequenceEqual("SQLite format 3\0"u8))
            {
                throw new BackupException(NotABackup);
            }
        }

        try
        {
            using var connection = OpenAlone(path, SqliteOpenMode.ReadOnly);
            connection.Execute("PRAGMA trusted_schema=OFF");
            if (connection.Query("PRAGMA integrity_check", r => r.GetString(0)) is not ["ok"])
            {
                throw new BackupException("La copia está dañada.");
            }

            var version = connection.Query("PRAGMA user_version", r => r.GetInt64(0)).Single();
            if (version > Database.SchemaVersion)
            {
                throw new BackupException("La copia es de una versión posterior de la aplicación.");
            }

            var tables = TablesIn(connection, "main");
            if (version < 1 || !Required.All(tables.Contains))
            {
                throw new BackupException(NotABackup);
            }

            CheckOrigin(DataOrigins.Of(connection), expected);
        }
        catch (SqliteException)
        {
            throw new BackupException(NotABackup);
        }
    }

    private static void CheckOrigin(DataOrigin? found, DataOrigin expected)
    {
        if (found != expected)
        {
            throw new BackupException(found switch
            {
                DataOrigin.Simulated =>
                    "Es una copia del simulador: sus datos son inventados y no se mezclan con los de tu coche.",
                DataOrigin.Real => "Es una copia de datos de un coche: en el simulador no se restaura.",
                _ => "La copia no dice si sus datos son de un coche o del simulador, o los mezcla: no se restaura.",
            });
        }
    }

    private static HashSet<string> TablesIn(SqliteConnection connection, string schema) => connection.Query(
        $"SELECT name FROM {schema}.sqlite_schema WHERE type = 'table' AND sql NOT LIKE 'CREATE VIRTUAL%'",
        r => r.GetString(0)).ToHashSet(StringComparer.Ordinal);

    private RestoreSummary Rebuild(string uploaded, string rebuilt)
    {
        new Database(rebuilt, database.Origin, pooled: false).Initialize();
        // Lo que se ha comprobado en el coche con esta instalación.
        var declared = OnlyHere
            .SelectMany(key => database.Read(c => c.Query(
                "SELECT key, value FROM setting WHERE key = $key", r => (Key: r.GetString(0), Value: r.GetString(1)),
                ("$key", key))))
            .ToList();
        try
        {
            using var connection = OpenAlone(rebuilt, SqliteOpenMode.ReadWrite);
            connection.Execute("PRAGMA foreign_keys=ON; PRAGMA trusted_schema=OFF");
            connection.Execute("ATTACH DATABASE $path AS copia", ("$path", uploaded));
            using var transaction = connection.BeginTransaction();
            var present = TablesIn(connection, "copia");
            foreach (var table in Tables.Where(present.Contains))
            {
                // Solo las columnas que existen en los dos lados: las copias antiguas tienen menos.
                var columns = string.Join(", ", connection.Query(
                    "SELECT name FROM pragma_table_info($table, 'main') " +
                    "WHERE name IN (SELECT name FROM pragma_table_info($table, 'copia'))",
                    r => $"\"{r.GetString(0)}\"", ("$table", table)));
                connection.Execute($"INSERT INTO main.{table}({columns}) SELECT {columns} FROM copia.{table}");
            }

            foreach (var key in OnlyHere)
            {
                connection.Execute("DELETE FROM main.setting WHERE key = $key", ("$key", key));
            }

            foreach (var (key, value) in declared)
            {
                connection.Execute("INSERT INTO main.setting(key, value) VALUES ($key, $value)",
                    ("$key", key), ("$value", value));
            }

            int Count(string table) => (int)connection.Query($"SELECT COUNT(*) FROM main.{table}", r => r.GetInt64(0))
                .Single();
            var summary = new RestoreSummary(
                Count("scan"), Count("maintenance_entry"), Count("reminder"), Count("recording"), "");
            transaction.Commit();
            return summary;
        }
        catch (SqliteException e) when (!PrivateFiles.IsDiskFull(e))
        {
            throw new BackupException($"La copia no se puede importar: {e.Message}");
        }
    }

    /// <summary>Sin reserva de conexiones: el fichero queda libre al cerrar y se puede borrar.</summary>
    private static SqliteConnection OpenAlone(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private string TemporaryPath(string kind) => Path.Combine(Folder, $"{kind}-{Guid.NewGuid():N}.tmp");
}
