using Microsoft.Data.Sqlite;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Tests.Service;

public sealed class DatabaseTests
{
    [Fact]
    public void Una_base_de_la_version_anterior_se_actualiza_sin_perder_datos()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-db-").FullName;
        var path = Path.Combine(directory, "v1.sqlite");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE vehicle(id INTEGER PRIMARY KEY, vin TEXT UNIQUE, created_at TEXT NOT NULL);
                CREATE TABLE scan(id INTEGER PRIMARY KEY, vehicle_id INTEGER NOT NULL REFERENCES vehicle(id),
                    started_at TEXT NOT NULL, finished_at TEXT, complete INTEGER NOT NULL, problem TEXT,
                    odometer_km INTEGER);
                CREATE TABLE audit(id INTEGER PRIMARY KEY, at TEXT NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL);
                INSERT INTO audit VALUES (1, '2026-12-01T09:00:00+00:00', 'servicio iniciado', '{"simulador":false}');
                INSERT INTO vehicle VALUES (1, NULL, '2026-12-01T10:00:00+00:00');
                INSERT INTO scan VALUES (1, 1, '2026-12-01T10:00:00+00:00', NULL, 1, NULL, 1234);
                PRAGMA user_version=1;
                """;
            command.ExecuteNonQuery();
        }

        var database = new Database(path, DataOrigin.Real);
        database.Initialize();
        var scans = new ScanStore(database, TimeProvider.System).List();

        var scan = Assert.Single(scans);
        Assert.Equal(1234, scan.OdometerKm);
        Assert.Null(scan.Scope);
        Assert.Equal(Database.SchemaVersion,
            database.Read(c => c.Query("PRAGMA user_version", r => r.GetInt32(0)).Single()));

        // Actualizar los datos no tiene vuelta atrás: se guarda una copia de cómo estaban, y solo la primera vez.
        new Database(path, DataOrigin.Real).Initialize();
        var copy = Assert.Single(Directory.GetFiles(directory, "antes-de-actualizar-v1-*.sqlite"));
        using (var before = new SqliteConnection($"Data Source={copy};Mode=ReadOnly;Pooling=False"))
        {
            before.Open();
            Assert.Equal(1, before.Query("PRAGMA user_version", r => r.GetInt32(0)).Single());
            Assert.Equal(1234, before.Query("SELECT odometer_km FROM scan", r => r.GetInt32(0)).Single());
        }

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(copy));
        }

        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void Una_base_nueva_no_deja_copias()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-db-").FullName;
        var database = new Database(Path.Combine(directory, "nueva.sqlite"), DataOrigin.Real, pooled: false);

        database.Initialize();
        database.Initialize();

        Assert.Empty(Directory.GetFiles(directory, "antes-de-*"));
        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void Una_base_de_la_version_2_recibe_los_intervalos_y_el_filtro()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-db-").FullName;
        var path = Path.Combine(directory, "v2.sqlite");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE vehicle(id INTEGER PRIMARY KEY, vin TEXT UNIQUE, created_at TEXT NOT NULL);
                CREATE TABLE scan(id INTEGER PRIMARY KEY, vehicle_id INTEGER NOT NULL REFERENCES vehicle(id),
                    started_at TEXT NOT NULL, finished_at TEXT, complete INTEGER NOT NULL, problem TEXT,
                    odometer_km INTEGER, scope TEXT);
                CREATE TABLE scan_module(scan_id INTEGER NOT NULL REFERENCES scan(id), address INTEGER NOT NULL,
                    status TEXT NOT NULL, problem TEXT, sgbd TEXT, immature INTEGER NOT NULL, identification_json TEXT,
                    identification_hex TEXT, faults_status TEXT NOT NULL, faults_problem TEXT,
                    faults_read INTEGER NOT NULL, info_status TEXT NOT NULL, info_json TEXT,
                    PRIMARY KEY(scan_id, address));
                CREATE TABLE audit(id INTEGER PRIMARY KEY, at TEXT NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL);
                INSERT INTO audit VALUES (1, '2026-12-01T09:00:00+00:00', 'servicio iniciado', '{"simulador":false}');
                INSERT INTO vehicle VALUES (1, NULL, '2026-12-01T10:00:00+00:00');
                INSERT INTO scan VALUES (1, 1, '2026-12-01T10:00:00+00:00', NULL, 1, NULL, 1234, NULL);
                INSERT INTO scan_module VALUES (1, 18, 'Ok', NULL, 'd71n47c0', 0, NULL, NULL, 'Ok', NULL, 1, 'Ok', NULL);
                PRAGMA user_version=2;
                """;
            command.ExecuteNonQuery();
        }

        var database = new Database(path, DataOrigin.Real);
        database.Initialize();
        var store = new ScanStore(database, TimeProvider.System);

        var module = Assert.Single(store.Get(1)!.Result.Modules);
        Assert.Equal("d71n47c0", module.Sgbd);
        Assert.Null(module.Intervals);
        Assert.Empty(store.LatestIntervals(1));
        Assert.Empty(store.FilterReadings(1, 10));
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }
}
