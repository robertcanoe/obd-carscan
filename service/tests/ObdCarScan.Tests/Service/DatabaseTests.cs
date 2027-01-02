using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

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
        var scans = Cars.Scans(database).List();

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

    /// <summary>Con el nombre de una copia y a medias, parecería una de la que fiarse. Aquí falla porque los datos están dañados.</summary>
    [Fact]
    public void Si_la_copia_de_antes_no_se_puede_terminar_no_queda_a_medias_y_no_se_actualiza()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-db-").FullName;
        var path = Path.Combine(directory, "v1.sqlite");
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            connection.Execute("""
                CREATE TABLE audit(id INTEGER PRIMARY KEY, at TEXT NOT NULL, kind TEXT NOT NULL, detail TEXT NOT NULL);
                INSERT INTO audit VALUES (1, '2026-12-01T09:00:00+00:00', 'servicio iniciado', '{"simulador":false}');
                WITH RECURSIVE n(i) AS (SELECT 2 UNION ALL SELECT i + 1 FROM n WHERE i < 4000)
                    INSERT INTO audit SELECT i, '2026-12-01T09:00:00+00:00', 'relleno', '{"texto":"' || hex(randomblob(40)) || '"}' FROM n;
                PRAGMA user_version=1;
                """);
        }

        var damaged = File.ReadAllBytes(path);
        new Random(1).NextBytes(damaged.AsSpan(4096 * 60, 4096 * 4));
        File.WriteAllBytes(path, damaged);

        var error = Assert.Throws<SqliteException>(() => new Database(path, DataOrigin.Real, pooled: false).Initialize());

        Assert.Equal(11, error.SqliteErrorCode);
        Assert.Empty(Directory.GetFiles(directory, "antes-de-*"));
        using (var after = new SqliteConnection($"Data Source={path};Mode=ReadOnly;Pooling=False"))
        {
            after.Open();
            Assert.Equal(1, after.Query("PRAGMA user_version", r => r.GetInt32(0)).Single());
        }

        Directory.Delete(directory, recursive: true);
    }

    [Fact]
    public void Se_reconoce_que_no_queda_sitio_en_el_disco()
    {
        Assert.True(PrivateFiles.IsDiskFull(new SqliteException("database or disk is full", 13)));
        Assert.True(PrivateFiles.IsDiskFull(new IOException("No space left on device", 28)));
        Assert.True(PrivateFiles.IsDiskFull(new IOException("Espacio en disco insuficiente", unchecked((int)0x80070070))));
        Assert.False(PrivateFiles.IsDiskFull(new SqliteException("malformed", 11)));
        Assert.False(PrivateFiles.IsDiskFull(new IOException("Input/output error", 5)));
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

    /// <summary>Hasta la 7 solo había un coche: lo guardado, con sus paneles y sus límites, es del E90.</summary>
    [Fact]
    public void Lo_guardado_cuando_solo_habia_un_coche_sigue_siendo_del_E90()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-db-").FullName;
        var path = Path.Combine(directory, "v7.sqlite");
        var old = new Database(path, DataOrigin.Real, pooled: false);
        old.Initialize();
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            // La base de ahora, con las tablas como eran en la 7.
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                DROP TABLE threshold;
                CREATE TABLE threshold(parameter TEXT PRIMARY KEY, minimum REAL, maximum REAL);
                INSERT INTO threshold VALUES ('ITOEL', NULL, 120);
                ALTER TABLE panel DROP COLUMN model;
                INSERT INTO panel(name, position, parameters) VALUES ('Mío', 0, '["INMOT"]');
                ALTER TABLE vehicle DROP COLUMN model;
                INSERT INTO vehicle(id, vin, created_at) VALUES (1, 'VINDEPRUEBA00000A', '2026-12-01T10:00:00+00:00');
                INSERT INTO scan(id, vehicle_id, started_at, complete) VALUES (1, 1, '2026-12-01T10:00:00+00:00', 1);
                PRAGMA user_version=7;
                """;
            command.ExecuteNonQuery();
        }

        var database = new Database(path, DataOrigin.Real, pooled: false);
        database.Initialize();
        var cars = Cars.In(database);
        var scans = new ScanStore(database, TimeProvider.System, cars);
        var panels = new PanelStore(database, cars);
        var thresholds = new ThresholdStore(database, cars);

        Assert.Equal(CarModel.E90, scans.CurrentVehicle()!.Model);
        Assert.Single(scans.List());
        Assert.Equal("Mío", Assert.Single(panels.Get().Panels).Name);
        Assert.Equal(new Threshold("ITOEL", null, 120), Assert.Single(thresholds.List()));

        cars.Select(CarModel.F31);

        Assert.Null(scans.CurrentVehicle());
        Assert.Empty(scans.List());
        Assert.False(panels.Get().Custom);
        Assert.Empty(thresholds.List());
        // Los límites de uno no pisan los del otro, aunque sean del mismo valor.
        Assert.Null(thresholds.Replace([new Threshold("ITOEL", null, 110)]));
        cars.Select(CarModel.E90);
        Assert.Equal(120, Assert.Single(thresholds.List()).Maximum);

        // Y volver a abrirla no repite nada.
        new Database(path, DataOrigin.Real, pooled: false).Initialize();
        Assert.Equal(120, Assert.Single(thresholds.List()).Maximum);
        Directory.Delete(directory, recursive: true);
    }

    /// <summary>Hasta la 8 no se anotaba a qué coche se le preguntaba. Eran los dos BMW: cuenta en ellos, y no en los de después.</summary>
    [Fact]
    public void Lo_anotado_antes_de_saber_de_que_coche_era_cuenta_solo_en_los_BMW()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-db-").FullName;
        var path = Path.Combine(directory, "v8.sqlite");
        new Database(path, DataOrigin.Real, pooled: false).Initialize();
        using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            connection.Open();
            connection.Execute("""
                ALTER TABLE telegram DROP COLUMN model;
                INSERT INTO telegram(at, address, addressing, request_hex, status, duration_ms)
                    VALUES ('2026-12-28T10:00:00+00:00', 18, 'physical', '1A80', 'NoResponse', 300);
                PRAGMA user_version=8;
                """);
        }

        var database = new Database(path, DataOrigin.Real, pooled: false);
        database.Initialize();
        var log = new LogStore(database, TimeProvider.System, NullLogger<LogStore>.Instance);
        log.Telegram(new Exchange
        {
            Address = 0x01, Request = [0x03], Status = ExchangeStatus.NoResponse, StartedAt = DateTimeOffset.UtcNow, Duration = TimeSpan.Zero,
        }, Addressing.Physical, CarModel.Rapid, null, null);

        Assert.Single(Directory.GetFiles(directory, "antes-de-actualizar-v8-*.sqlite"));
        foreach (var bmw in new[] { CarModel.E90, CarModel.F31 })
        {
            Assert.Equal("1A80", Assert.Single(log.RequestCounts(bmw)).Request);
            Assert.Equal("1A80", Assert.Single(log.Failures(bmw, 10)).Request);
        }

        Assert.Equal("03", Assert.Single(log.RequestCounts(CarModel.Rapid)).Request);
        Assert.Equal("rapid", Assert.Single(log.Failures(CarModel.Rapid, 10)).Car);
        Assert.Equal(["rapid", null], log.Telegrams(10).Select(t => t.Car));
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
        var store = Cars.Scans(database);

        var module = Assert.Single(store.Get(1)!.Result.Modules);
        Assert.Equal("d71n47c0", module.Sgbd);
        Assert.Null(module.Intervals);
        Assert.Empty(store.LatestIntervals(1));
        Assert.Empty(store.FilterReadings(1, 10));
        SqliteConnection.ClearAllPools();
        Directory.Delete(directory, recursive: true);
    }
}
