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
                INSERT INTO vehicle VALUES (1, NULL, '2026-12-01T10:00:00+00:00');
                INSERT INTO scan VALUES (1, 1, '2026-12-01T10:00:00+00:00', NULL, 1, NULL, 1234);
                PRAGMA user_version=1;
                """;
            command.ExecuteNonQuery();
        }

        var database = new Database(path);
        database.Initialize();
        var scans = new ScanStore(database, TimeProvider.System).List();

        var scan = Assert.Single(scans);
        Assert.Equal(1234, scan.OdometerKm);
        Assert.Null(scan.Scope);
        Assert.Equal(Database.SchemaVersion,
            database.Read(c => c.Query("PRAGMA user_version", r => r.GetInt32(0)).Single()));
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }
}
