using Microsoft.Data.Sqlite;

namespace ObdCarScan.Service.Storage;

/// <summary>La base de datos no es de este programa o de este modo; el mensaje es para el usuario.</summary>
public sealed class WrongDatabaseException(string message) : Exception(message);

/// <summary>
/// La base de datos de la aplicación (sección 6.6). Los registros de operaciones, telegramas y
/// auditoría son de solo inserción: no hay forma de editarlos ni borrarlos desde el servicio.
/// </summary>
public sealed class Database
{
    public const int SchemaVersion = 9;

    /// <summary>Cómo empieza el nombre de las copias que se guardan antes de actualizar los datos.</summary>
    public const string BeforeUpgrade = "antes-de-actualizar-v";

    private readonly string _connectionString;

    /// <param name="origin">Qué datos se van a guardar: una base ya creada con los otros no se abre.</param>
    /// <param name="pooled">Sin reserva de conexiones, el fichero queda libre al cerrarlas.</param>
    public Database(string path, DataOrigin origin, bool pooled = true)
    {
        Path = path;
        Origin = origin;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = path, Pooling = pooled }.ToString();
    }

    public string Path { get; }

    public DataOrigin Origin { get; }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        connection.Execute("PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;");
        return connection;
    }

    public T Read<T>(Func<SqliteConnection, T> query)
    {
        using var connection = Open();
        return query(connection);
    }

    public T Write<T>(Func<SqliteConnection, T> change)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var result = change(connection);
        transaction.Commit();
        return result;
    }

    public void Write(Action<SqliteConnection> change) => Write(connection =>
    {
        change(connection);
        return 0;
    });

    public void Initialize()
    {
        PrivateFiles.CreateFolder(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!);
        PrivateFiles.Create(Path);
        using var connection = Open();
        connection.Execute("PRAGMA journal_mode=WAL;");
        var version = connection.Query("PRAGMA user_version", r => r.GetInt64(0)).Single();
        if (version > SchemaVersion)
        {
            throw new WrongDatabaseException(
                $"La base de datos {Path} es de una versión posterior de la aplicación.");
        }

        if (version > 0)
        {
            CheckOrigin(connection);
        }

        if (version > 0 && version < SchemaVersion)
        {
            // Actualizar los datos no tiene vuelta atrás: antes se guarda cómo estaban.
            KeepCopy(connection, version);
        }

        using var transaction = connection.BeginTransaction();
        // Antes de la 8 los límites eran de un solo coche, y su clave no se puede cambiar sin rehacer la tabla.
        var oneCar = version is > 0 and < 8 && connection.Query(
            "SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'threshold'", _ => 1).Count > 0;
        if (oneCar)
        {
            connection.Execute("ALTER TABLE threshold RENAME TO threshold_e90");
        }

        connection.Execute(Schema);
        if (oneCar)
        {
            connection.Execute("INSERT INTO threshold(parameter, minimum, maximum) SELECT parameter, minimum, maximum FROM threshold_e90");
            connection.Execute("DROP TABLE threshold_e90");
        }

        // Las tablas recién creadas ya traen todas las columnas; a las de versiones anteriores se añaden las
        // que les falten.
        if (version > 0 && version < SchemaVersion)
        {
            AddColumn(connection, "scan", "scope");
            AddColumn(connection, "scan", "filter_json");
            AddColumn(connection, "scan_module", "intervals_status");
            AddColumn(connection, "scan_module", "intervals_problem");
            AddColumn(connection, "scan_module", "intervals_json");
            AddColumn(connection, "scan", "voltage", "REAL");
            AddColumn(connection, "scan", "note");
            AddColumn(connection, "telegram", "resent", "INTEGER");
            // Lo anotado antes de la 9 no dice de qué coche es: solo se sabe que era uno de los dos BMW.
            AddColumn(connection, "telegram", "model");
            // Hasta ahora solo había un modelo.
            AddColumn(connection, "vehicle", "model", OneModel);
            AddColumn(connection, "panel", "model", OneModel);
        }

        connection.Execute(
            "INSERT INTO origin(id, kind) SELECT 1, $kind WHERE NOT EXISTS (SELECT 1 FROM origin)",
            ("$kind", DataOrigins.Name(Origin)));
        connection.Execute($"PRAGMA user_version={SchemaVersion}");
        transaction.Commit();
    }

    /// <summary>Una copia de los datos tal como los dejó la versión anterior, por si hubiera que volver a ella.</summary>
    private void KeepCopy(SqliteConnection connection, long version)
    {
        var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
        var copy = System.IO.Path.Combine(folder,
            $"{BeforeUpgrade}{version}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{System.IO.Path.GetFileName(Path)}");
        PrivateFiles.CopyDatabase(connection, copy);
    }

    /// <summary>
    /// Una base con datos del simulador no se abre como si fueran del coche, ni al revés; y si no consta de dónde son,
    /// tampoco.
    /// </summary>
    private void CheckOrigin(SqliteConnection connection)
    {
        var found = DataOrigins.Of(connection);
        if (found == Origin
            || (found is null && connection.Query("SELECT COUNT(*) FROM vehicle", r => r.GetInt64(0)).Single() == 0))
        {
            return;
        }

        throw new WrongDatabaseException(found switch
        {
            DataOrigin.Simulated =>
                $"{Path} tiene datos inventados por el simulador. Quítala de la carpeta de datos y vuelve a arrancar.",
            DataOrigin.Real => $"{Path} tiene datos de un coche: el simulador no la abre.",
            _ => $"{Path} mezcla datos de un coche con otros del simulador, o no dice de dónde son. Apártala de la carpeta " +
                "de datos para empezar una nueva. Si restauraste una copia del simulador, lo que había antes está en los " +
                "ficheros «antes-de-restaurar» de esa carpeta.",
        });
    }

    private static void AddColumn(SqliteConnection connection, string table, string column, string type = "TEXT")
    {
        var exists = connection.Query(
            "SELECT 1 FROM pragma_table_info($table) WHERE name = $column", _ => 1,
            ("$table", table), ("$column", column)).Count > 0;
        if (!exists)
        {
            connection.Execute($"ALTER TABLE {table} ADD COLUMN {column} {type}");
        }
    }

    private const string OneModel = "TEXT NOT NULL DEFAULT 'e90'";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS origin(
            id INTEGER PRIMARY KEY CHECK(id = 1), kind TEXT NOT NULL CHECK(kind IN ('real', 'simulated')));
        CREATE TRIGGER IF NOT EXISTS origin_no_update BEFORE UPDATE ON origin
            BEGIN SELECT RAISE(ABORT, 'El origen de los datos no cambia'); END;
        CREATE TRIGGER IF NOT EXISTS origin_no_delete BEFORE DELETE ON origin
            BEGIN SELECT RAISE(ABORT, 'El origen de los datos no cambia'); END;

        CREATE TABLE IF NOT EXISTS vehicle(
            id INTEGER PRIMARY KEY, vin TEXT UNIQUE, created_at TEXT NOT NULL, model TEXT NOT NULL DEFAULT 'e90');
        CREATE TABLE IF NOT EXISTS module(
            vehicle_id INTEGER NOT NULL REFERENCES vehicle(id), address INTEGER NOT NULL, sgbd TEXT,
            part_number TEXT, variant_index INTEGER, family TEXT, production_date TEXT, coding_index INTEGER,
            hardware INTEGER, supplier INTEGER, software TEXT,
            first_seen TEXT NOT NULL, last_seen TEXT NOT NULL, PRIMARY KEY(vehicle_id, address));
        CREATE TABLE IF NOT EXISTS scan(
            id INTEGER PRIMARY KEY, vehicle_id INTEGER NOT NULL REFERENCES vehicle(id), started_at TEXT NOT NULL,
            finished_at TEXT, complete INTEGER NOT NULL, problem TEXT, odometer_km INTEGER, scope TEXT, filter_json TEXT,
            voltage REAL, note TEXT);
        CREATE TABLE IF NOT EXISTS scan_module(
            scan_id INTEGER NOT NULL REFERENCES scan(id), address INTEGER NOT NULL, status TEXT NOT NULL,
            problem TEXT, sgbd TEXT, immature INTEGER NOT NULL, identification_json TEXT, identification_hex TEXT,
            faults_status TEXT NOT NULL, faults_problem TEXT, faults_read INTEGER NOT NULL,
            info_status TEXT NOT NULL, info_json TEXT, intervals_status TEXT, intervals_problem TEXT,
            intervals_json TEXT, PRIMARY KEY(scan_id, address));
        CREATE TABLE IF NOT EXISTS fault(
            id INTEGER PRIMARY KEY, scan_id INTEGER NOT NULL REFERENCES scan(id), address INTEGER NOT NULL,
            code INTEGER NOT NULL, status INTEGER NOT NULL, detail_status TEXT NOT NULL, detail_problem TEXT,
            detail_json TEXT, detail_hex TEXT);
        CREATE INDEX IF NOT EXISTS ix_fault_scan ON fault(scan_id, address);
        CREATE INDEX IF NOT EXISTS ix_fault_code ON fault(address, code);

        CREATE TABLE IF NOT EXISTS maintenance_entry(
            id INTEGER PRIMARY KEY, vehicle_id INTEGER NOT NULL REFERENCES vehicle(id), date TEXT NOT NULL,
            km INTEGER, title TEXT NOT NULL, parts TEXT, cost REAL, notes TEXT, service_kind INTEGER,
            created_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS reminder(
            id INTEGER PRIMARY KEY, vehicle_id INTEGER NOT NULL REFERENCES vehicle(id), title TEXT NOT NULL,
            due_km INTEGER, due_date TEXT, interval_km INTEGER, interval_months INTEGER, done_at TEXT);

        CREATE TABLE IF NOT EXISTS recording(
            id INTEGER PRIMARY KEY, vehicle_id INTEGER NOT NULL REFERENCES vehicle(id), name TEXT NOT NULL,
            started_at TEXT NOT NULL, stopped_at TEXT, sgbd TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS channel(
            recording_id INTEGER NOT NULL REFERENCES recording(id) ON DELETE CASCADE, position INTEGER NOT NULL,
            parameter TEXT NOT NULL, unit TEXT, label TEXT NOT NULL, PRIMARY KEY(recording_id, position));
        CREATE TABLE IF NOT EXISTS sample(
            recording_id INTEGER NOT NULL REFERENCES recording(id) ON DELETE CASCADE, t_ms INTEGER NOT NULL,
            vals BLOB NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_sample ON sample(recording_id, t_ms);
        CREATE TABLE IF NOT EXISTS marker(
            recording_id INTEGER NOT NULL REFERENCES recording(id) ON DELETE CASCADE, t_ms INTEGER NOT NULL,
            label TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS panel(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, position INTEGER NOT NULL, parameters TEXT NOT NULL,
            model TEXT NOT NULL DEFAULT 'e90');
        CREATE TABLE IF NOT EXISTS threshold(
            model TEXT NOT NULL DEFAULT 'e90', parameter TEXT NOT NULL, minimum REAL, maximum REAL,
            PRIMARY KEY(model, parameter));
        CREATE TABLE IF NOT EXISTS setting(key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS cable_check(id INTEGER PRIMARY KEY, at TEXT NOT NULL, result_json TEXT NOT NULL);

        CREATE TABLE IF NOT EXISTS operation_event(
            id INTEGER PRIMARY KEY, operation_id TEXT NOT NULL, at TEXT NOT NULL, stage TEXT NOT NULL,
            kind TEXT NOT NULL, address INTEGER, detail TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS telegram(
            id INTEGER PRIMARY KEY, at TEXT NOT NULL, job_id TEXT, job_kind TEXT, address INTEGER NOT NULL,
            addressing TEXT NOT NULL, request_hex TEXT NOT NULL, response_hex TEXT, status TEXT NOT NULL,
            nrc INTEGER, duration_ms REAL NOT NULL, error TEXT, resent INTEGER, model TEXT);
        CREATE TABLE IF NOT EXISTS audit(
            id INTEGER PRIMARY KEY, at TEXT NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL);
        CREATE TRIGGER IF NOT EXISTS telegram_no_update BEFORE UPDATE ON telegram
            BEGIN SELECT RAISE(ABORT, 'El registro es de solo inserción'); END;
        CREATE TRIGGER IF NOT EXISTS telegram_no_delete BEFORE DELETE ON telegram
            BEGIN SELECT RAISE(ABORT, 'El registro es de solo inserción'); END;
        CREATE TRIGGER IF NOT EXISTS audit_no_update BEFORE UPDATE ON audit
            BEGIN SELECT RAISE(ABORT, 'El registro es de solo inserción'); END;
        CREATE TRIGGER IF NOT EXISTS audit_no_delete BEFORE DELETE ON audit
            BEGIN SELECT RAISE(ABORT, 'El registro es de solo inserción'); END;
        CREATE TRIGGER IF NOT EXISTS operation_no_update BEFORE UPDATE ON operation_event
            BEGIN SELECT RAISE(ABORT, 'El registro es de solo inserción'); END;
        CREATE TRIGGER IF NOT EXISTS operation_no_delete BEFORE DELETE ON operation_event
            BEGIN SELECT RAISE(ABORT, 'El registro es de solo inserción'); END;
        """;
}
