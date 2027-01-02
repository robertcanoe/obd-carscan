using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Storage;

public sealed record VehicleRecord(long Id, string? Vin, DateTimeOffset CreatedAt, CarModel Model);

public sealed record ModuleRecord(
    int Address, string? Sgbd, string? PartNumber, int? VariantIndex, string? Family, DateOnly? ProductionDate,
    int? CodingIndex, int? Hardware, int? Supplier, IReadOnlyList<string> Software, DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen);

/// <param name="Scope">Direcciones de un reintento parcial; null si fue completo.</param>
/// <param name="VehicleId">El coche escaneado: dos lecturas de coches distintos no se comparan.</param>
/// <param name="VinMasked">Su bastidor, oculto salvo el final; null si no se pudo leer.</param>
/// <param name="Voltage">La tensión más baja leída durante el escaneo.</param>
/// <param name="Note">Lo que el usuario ha apuntado de él: «antes de cambiar la EGR».</param>
public sealed record ScanSummary(
    long Id, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, bool Complete, string? Problem, int Modules,
    int Faults, int ModulesWithoutAnswer, int? OdometerKm, IReadOnlyList<int>? Scope, long VehicleId, string? VinMasked,
    double? Voltage, string? Note);

public sealed record StoredScan(long Id, long VehicleId, ScanResult Result, string? Note = null);

public sealed record SavedScan(long Id, long VehicleId);

/// <summary>La última lectura de un módulo, sea cual sea el escaneo del que salió.</summary>
public sealed record ModuleRead(long ScanId, DateTimeOffset At, ModuleScan Module);

/// <param name="Read">False si en ese escaneo no se pudo leer la lista de averías del módulo.</param>
/// <param name="Status">Estado de la avería, o null si no estaba.</param>
public sealed record FaultHistoryEntry(long ScanId, DateTimeOffset At, bool Read, int? Status);

public sealed class ScanStore(Database database, TimeProvider time, CarSelection cars)
{
    /// <param name="Symptom">
    /// Cómo se llamaba <paramref name="Extended"/> hasta el esquema 3: solo se lee de escaneos antiguos.
    /// </param>
    private sealed record StoredDetail(
        byte? Extended, ushort? PCode, int? Frequency, int? Counter, List<FaultRecord> Records, byte? Symptom = null,
        int? Urgency = null);

    /// <summary>Cuántas centralitas tienen que ser las mismas para reconocer un coche sin su bastidor.</summary>
    private const int SameModules = 3;

    /// <summary>Del modelo elegido, el coche escaneado más recientemente.</summary>
    public VehicleRecord? CurrentVehicle() => database.Read(Current);

    /// <summary>El coche del libro de mantenimiento: el último visto o, si no hay ninguno, uno todavía sin leer.</summary>
    public VehicleRecord CurrentOrNew() => database.Write(c => Current(c) ?? Create(c, null, cars.Current));

    /// <summary>
    /// El coche al que se está conectado, por su electrónica del motor: para lo que se guarda sin haber escaneado.
    /// </summary>
    /// <param name="sameVehicle">El que ya se reconoció en esta conexión.</param>
    /// <param name="vin">El bastidor, si el coche lo ha dado al conectar: entonces no hay nada que suponer.</param>
    public VehicleRecord WithEngine(Identification engine, long? sameVehicle, string? vin = null) => database.Write(c =>
    {
        var vehicles = Vehicles(c, cars.Current);
        if (vehicles.FirstOrDefault(v => vin is null ? v.Id == sameVehicle : v.Vin == vin) is { } connected)
        {
            return connected;
        }

        var module = new ModuleScan(cars.Current.EngineAddress) { Identification = engine };
        var found = (vin is null
                ? vehicles.FirstOrDefault(v => Modules(c, v.Id).Any(m => m.Address == module.Address && Same(m, module) == true))
                : null)
            ?? NeverConnected(c, vehicles);
        if (found is null)
        {
            found = Create(c, vin, cars.Current);
            Remember(c, found.Id, module);
        }
        else if (vin is not null)
        {
            c.Execute("UPDATE vehicle SET vin = $vin WHERE id = $id", ("$vin", vin), ("$id", found.Id));
            found = found with { Vin = vin };
        }

        return found;
    });

    public VehicleRecord? Vehicle(long id) => database.Read(c => Vehicles(c).FirstOrDefault(v => v.Id == id));

    public VehicleRecord? Vehicle(string vin) => database.Read(c => Vehicles(c).FirstOrDefault(v => v.Vin == vin));

    /// <summary>Los bastidores conocidos: ninguno sale en lo que se exporta sin pedirlo.</summary>
    public IReadOnlyList<string> Vins() => database.Read(c => Vehicles(c).Select(v => v.Vin).OfType<string>().ToList());

    private VehicleRecord? Current(SqliteConnection c) => Vehicles(c, cars.Current).FirstOrDefault();

    /// <summary>Todos los coches, el escaneado más recientemente primero.</summary>
    /// <param name="model">Solo los de un modelo.</param>
    private static IReadOnlyList<VehicleRecord> Vehicles(SqliteConnection c, CarModel? model = null) => c.Query(
        """
        SELECT v.id, v.vin, v.created_at, v.model FROM vehicle v
        LEFT JOIN scan s ON s.vehicle_id = v.id
        WHERE $model IS NULL OR v.model = $model
        GROUP BY v.id ORDER BY MAX(s.started_at) DESC, v.id DESC
        """,
        r => new VehicleRecord(r.GetInt64(0), r.TextOrNull(1), r.Time(2), Model(r.GetString(3))), ("$model", model?.Id));

    internal static CarModel Model(string id) =>
        CarModel.Find(id) ?? throw new InvalidDataException($"Los datos son de un coche que esta versión no conoce ({id}).");

    public IReadOnlyList<ModuleRecord> Modules(long vehicleId) => database.Read(c => Modules(c, vehicleId));

    private static IReadOnlyList<ModuleRecord> Modules(SqliteConnection c, long vehicleId) => c.Query(
        """
        SELECT address, sgbd, part_number, variant_index, family, production_date, coding_index, hardware, supplier,
            software, first_seen, last_seen FROM module WHERE vehicle_id = $vehicle ORDER BY address
        """,
        r => new ModuleRecord(r.GetInt32(0), r.TextOrNull(1), r.TextOrNull(2), (int?)r.LongOrNull(3), r.TextOrNull(4),
            r.TextOrNull(5) is { } date ? DateOnly.Parse(date, CultureInfo.InvariantCulture) : null,
            (int?)r.LongOrNull(6), (int?)r.LongOrNull(7), (int?)r.LongOrNull(8),
            r.TextOrNull(9)?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [], r.Time(10), r.Time(11)),
        ("$vehicle", vehicleId));

    /// <param name="sameVehicle">El coche que ya se reconoció en esta misma conexión, si lo hay.</param>
    public SavedScan Save(ScanResult scan, long? sameVehicle = null) => database.Write(c =>
    {
        var vehicle = VehicleOf(c, scan, sameVehicle);
        var id = c.Insert(
            """
            INSERT INTO scan(vehicle_id, started_at, finished_at, complete, problem, odometer_km, scope, filter_json, voltage)
            VALUES ($vehicle, $started, $finished, $complete, $problem, $km, $scope, $filter, $voltage)
            """,
            ("$vehicle", vehicle.Id), ("$started", scan.StartedAt.Stamp()), ("$finished", scan.FinishedAt?.Stamp()),
            ("$complete", scan.Complete ? 1 : 0), ("$problem", scan.Problem), ("$km", scan.OdometerKm),
            ("$scope", scan.Scope is null ? null : string.Join(',', scan.Scope.Select(a => a.ToString("X2")))),
            ("$filter", scan.Filter is null ? null : Json(scan.Filter)), ("$voltage", scan.Voltage));
        foreach (var module in scan.Modules)
        {
            SaveModule(c, id, module);
            Remember(c, vehicle.Id, module);
        }

        return new SavedScan(id, vehicle.Id);
    });

    /// <summary>
    /// A qué coche pertenece un escaneo. Lo dice el bastidor; sin él, la conexión en la que ya se reconoció o las piezas de
    /// sus centralitas. Si nada lo dice es un coche nuevo: nunca se atribuye al último visto por no saber más.
    /// </summary>
    private VehicleRecord VehicleOf(SqliteConnection c, ScanResult scan, long? sameVehicle)
    {
        var vehicles = Vehicles(c, scan.Model);
        if (scan.Vin is { } vin && vehicles.FirstOrDefault(v => v.Vin == vin) is { } known)
        {
            return known;
        }

        // Con un bastidor que no se conocía solo puede ser uno de los que aún no lo tienen.
        var candidates = scan.Vin is null ? vehicles : vehicles.Where(v => v.Vin is null).ToList();
        var found = candidates.FirstOrDefault(v => v.Id == sameVehicle)
            ?? candidates.FirstOrDefault(v => IsSameCar(Modules(c, v.Id), scan.Modules))
            ?? NeverConnected(c, vehicles);
        if (found is null)
        {
            return Create(c, scan.Vin, scan.Model);
        }

        if (scan.Vin is not null)
        {
            c.Execute("UPDATE vehicle SET vin = $vin WHERE id = $id", ("$vin", scan.Vin), ("$id", found.Id));
        }

        return found with { Vin = scan.Vin ?? found.Vin };
    }

    /// <summary>El libro se pudo empezar antes de conectar ningún coche: ese es el primero que se conecta.</summary>
    private static VehicleRecord? NeverConnected(SqliteConnection c, IReadOnlyList<VehicleRecord> vehicles) =>
        vehicles is [{ Vin: null } only] && c.Query(
            "SELECT 1 FROM scan WHERE vehicle_id = $id UNION SELECT 1 FROM module WHERE vehicle_id = $id", _ => 1,
            ("$id", only.Id)).Count == 0
            ? only
            : null;

    /// <summary>
    /// Mismas piezas, fabricadas el mismo día, en casi todas las centralitas que se pueden comparar: alguna se ha podido
    /// sustituir.
    /// </summary>
    private static bool IsSameCar(IReadOnlyList<ModuleRecord> known, IReadOnlyList<ModuleScan> read)
    {
        var compared = read
            .Select(m => known.FirstOrDefault(k => k.Address == m.Address) is { } record ? Same(record, m) : null)
            .Where(same => same is not null)
            .ToList();
        var equal = compared.Count(same => same == true);
        return equal >= SameModules && equal * 4 >= compared.Count * 3;
    }

    /// <summary>Null si alguna de las dos no dice su pieza o su fecha.</summary>
    private static bool? Same(ModuleRecord known, ModuleScan read) =>
        read.Identification is { PartNumber: { } part, ProductionDate: { } date }
        && known is { PartNumber: { } knownPart, ProductionDate: { } knownDate }
            ? part == knownPart && date == knownDate
            : null;

    private VehicleRecord Create(SqliteConnection c, string? vin, CarModel model)
    {
        var now = time.GetUtcNow();
        var id = c.Insert("INSERT INTO vehicle(vin, created_at, model) VALUES ($vin, $at, $model)",
            ("$vin", vin), ("$at", now.Stamp()), ("$model", model.Id));
        return new VehicleRecord(id, vin, now, model);
    }

    /// <summary>Los escaneos del modelo elegido.</summary>
    /// <param name="vehicleId">Solo los de un coche, sea del modelo que sea.</param>
    public IReadOnlyList<ScanSummary> List(int limit = 1000, long? vehicleId = null) => database.Read(c => c.Query(
        """
        SELECT s.id, s.started_at, s.finished_at, s.complete, s.problem,
            (SELECT COUNT(*) FROM scan_module m WHERE m.scan_id = s.id AND m.status = 'Ok'),
            (SELECT COUNT(*) FROM fault f WHERE f.scan_id = s.id),
            (SELECT COUNT(*) FROM scan_module m WHERE m.scan_id = s.id AND m.status <> 'NotInstalled'
                AND (m.status <> 'Ok' OR m.faults_read = 0)),
            s.odometer_km, s.scope, s.vehicle_id, v.vin, s.voltage, s.note
        FROM scan s JOIN vehicle v ON v.id = s.vehicle_id
        WHERE s.vehicle_id = $vehicle OR ($vehicle IS NULL AND v.model = $model) ORDER BY s.id DESC LIMIT $limit
        """,
        r => new ScanSummary(r.GetInt64(0), r.Time(1), r.IsDBNull(2) ? null : r.Time(2), r.GetInt64(3) != 0,
            r.TextOrNull(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), (int?)r.LongOrNull(8),
            Scope(r.TextOrNull(9))?.Select(a => (int)a).ToList(), r.GetInt64(10),
            r.TextOrNull(11) is { } vin ? Vin.Mask(vin) : null, r.IsDBNull(12) ? null : r.GetDouble(12), r.TextOrNull(13)),
        ("$limit", limit), ("$vehicle", vehicleId), ("$model", cars.Current.Id)));

    /// <summary>El último escaneo completo de un coche (no un reintento de módulos sueltos).</summary>
    public ScanSummary? LatestFullScan(long vehicleId) => List(500, vehicleId).FirstOrDefault(s => s.Scope is null);

    /// <summary>La última lectura de cada módulo del coche.</summary>
    public IReadOnlyList<ModuleRead> LatestReads(long vehicleId) => database.Read(c =>
    {
        var latest = c.Query(
            """
            SELECT m.address, MAX(m.scan_id), s.started_at FROM scan_module m JOIN scan s ON s.id = m.scan_id
            WHERE s.vehicle_id = $vehicle GROUP BY m.address ORDER BY m.address
            """,
            r => (Address: (byte)r.GetInt64(0), Scan: r.GetInt64(1)),
            ("$vehicle", vehicleId));
        var model = Vehicles(c).First(v => v.Id == vehicleId).Model;
        var scans = latest.Select(l => l.Scan).Distinct().ToDictionary(id => id, id => ReadModules(c, id, model));
        var times = c.Query("SELECT id, started_at FROM scan WHERE vehicle_id = $vehicle",
            r => (Id: r.GetInt64(0), At: r.Time(1)), ("$vehicle", vehicleId)).ToDictionary(s => s.Id, s => s.At);
        return latest.Select(l => new ModuleRead(l.Scan, times[l.Scan], scans[l.Scan].First(m => m.Address == l.Address)))
            .ToList();
    });

    /// <summary>En qué escaneos ha aparecido una avería, del más reciente al más antiguo.</summary>
    public IReadOnlyList<FaultHistoryEntry> History(long vehicleId, byte address, int code, int limit = 20) =>
        database.Read(c => c.Query(
            """
            SELECT s.id, s.started_at, m.faults_read,
                (SELECT f.status FROM fault f WHERE f.scan_id = s.id AND f.address = m.address AND f.code = $code LIMIT 1)
            FROM scan s JOIN scan_module m ON m.scan_id = s.id AND m.address = $address
            WHERE s.vehicle_id = $vehicle ORDER BY s.id DESC LIMIT $limit
            """,
            r => new FaultHistoryEntry(r.GetInt64(0), r.Time(1), r.GetInt64(2) != 0, (int?)r.LongOrNull(3)),
            ("$vehicle", vehicleId), ("$address", (int)address), ("$code", code), ("$limit", limit)));

    /// <summary>Las últimas lecturas del filtro de partículas, de la más reciente a la más antigua.</summary>
    public IReadOnlyList<(DateTimeOffset At, FilterReading Reading)> FilterReadings(long vehicleId, int limit) =>
        database.Read(c => c.Query(
            """
            SELECT started_at, filter_json FROM scan WHERE vehicle_id = $vehicle AND filter_json IS NOT NULL
            ORDER BY id DESC LIMIT $limit
            """,
            r => (r.Time(0), JsonSerializer.Deserialize<FilterReading>(r.GetString(1), LogStore.JsonOptions)!),
            ("$vehicle", vehicleId), ("$limit", limit)));

    /// <summary>La última lectura buena de intervalos de cada módulo.</summary>
    public IReadOnlyList<(DateTimeOffset At, byte Address, IReadOnlyList<ServiceInterval> Intervals)> LatestIntervals(
        long vehicleId) => database.Read(c => c.Query(
        """
        SELECT s.started_at, m.address, m.intervals_json FROM scan_module m JOIN scan s ON s.id = m.scan_id
        WHERE s.vehicle_id = $vehicle AND m.intervals_json IS NOT NULL AND m.scan_id = (
            SELECT MAX(o.scan_id) FROM scan_module o JOIN scan t ON t.id = o.scan_id
            WHERE t.vehicle_id = $vehicle AND o.address = m.address AND o.intervals_json IS NOT NULL)
        ORDER BY m.address
        """,
        r => (r.Time(0), (byte)r.GetInt64(1),
            (IReadOnlyList<ServiceInterval>)JsonSerializer.Deserialize<List<ServiceInterval>>(r.GetString(2), LogStore.JsonOptions)!),
        ("$vehicle", vehicleId)));

    /// <summary>El último kilometraje que dio el coche.</summary>
    public (DateTimeOffset At, int Km)? LatestOdometer(long vehicleId) => database.Read(c => c.Query(
        "SELECT started_at, odometer_km FROM scan WHERE vehicle_id = $vehicle AND odometer_km IS NOT NULL ORDER BY id DESC LIMIT 1",
        r => ((DateTimeOffset, int)?)(r.Time(0), r.GetInt32(1)),
        ("$vehicle", vehicleId)).FirstOrDefault());

    public StoredScan? Get(long id) => database.Read(c =>
    {
        var header = c.Query(
            """
            SELECT vehicle_id, started_at, finished_at, complete, problem, odometer_km, scope, filter_json, voltage, note
            FROM scan WHERE id = $id
            """,
            r => (Vehicle: r.GetInt64(0), Started: r.Time(1), Finished: r.IsDBNull(2) ? (DateTimeOffset?)null : r.Time(2),
                Complete: r.GetInt64(3) != 0, Problem: r.TextOrNull(4), Km: (int?)r.LongOrNull(5),
                Scope: Scope(r.TextOrNull(6)), Filter: r.TextOrNull(7),
                Voltage: r.IsDBNull(8) ? (double?)null : r.GetDouble(8), Note: r.TextOrNull(9)),
            ("$id", id)).ToList();
        if (header.Count == 0)
        {
            return null;
        }

        var h = header[0];
        var model = Vehicles(c).First(v => v.Id == h.Vehicle).Model;
        return new StoredScan(id, h.Vehicle, new ScanResult
        {
            Model = model,
            StartedAt = h.Started,
            FinishedAt = h.Finished,
            Complete = h.Complete,
            Problem = h.Problem,
            OdometerKm = h.Km,
            Modules = ReadModules(c, id, model),
            Scope = h.Scope,
            Filter = h.Filter is null ? null : JsonSerializer.Deserialize<FilterReading>(h.Filter, LogStore.JsonOptions),
            Voltage = h.Voltage,
        }, h.Note);
    });

    /// <param name="note">Null para quitarla.</param>
    /// <returns>False si ese escaneo no existe.</returns>
    public bool SetNote(long id, string? note) => database.Write(c =>
        c.Execute("UPDATE scan SET note = $note WHERE id = $id", ("$note", note), ("$id", id)) > 0);

    private static void SaveModule(SqliteConnection c, long scanId, ModuleScan module)
    {
        c.Execute(
            """
            INSERT INTO scan_module(scan_id, address, status, problem, sgbd, immature, identification_json,
                identification_hex, faults_status, faults_problem, faults_read, info_status, info_json,
                intervals_status, intervals_problem, intervals_json)
            VALUES ($scan, $address, $status, $problem, $sgbd, $immature, $identification, $hex, $faultsStatus,
                $faultsProblem, $faultsRead, $infoStatus, $info, $intervalsStatus, $intervalsProblem, $intervals)
            """,
            ("$scan", scanId), ("$address", (int)module.Address), ("$status", module.Status.ToString()),
            ("$problem", module.Problem), ("$sgbd", module.Sgbd), ("$immature", module.Immature ? 1 : 0),
            ("$identification", module.Identification is null ? null : Json(module.Identification)),
            ("$hex", Hex(module.RawIdentification)), ("$faultsStatus", module.FaultsStatus.ToString()),
            ("$faultsProblem", module.FaultsProblem), ("$faultsRead", module.Faults is null ? 0 : 1),
            ("$infoStatus", module.InfoStatus.ToString()),
            ("$info", module.Info is null ? null : Json(module.Info.Select(e => new[] { e.Code, e.Status.Raw }))),
            ("$intervalsStatus", module.IntervalsStatus?.ToString()), ("$intervalsProblem", module.IntervalsProblem),
            ("$intervals", module.Intervals is null ? null : Json(module.Intervals)));
        foreach (var fault in module.Faults ?? [])
        {
            var detail = fault.Detail is null
                ? null
                : Json(new StoredDetail(fault.Detail.Extended, fault.Detail.PCode, fault.Detail.Frequency,
                    fault.Detail.Counter, [.. fault.Detail.Records], Urgency: fault.Detail.Urgency));
            c.Execute(
                """
                INSERT INTO fault(scan_id, address, code, status, detail_status, detail_problem, detail_json, detail_hex)
                VALUES ($scan, $address, $code, $status, $detailStatus, $problem, $detail, $hex)
                """,
                ("$scan", scanId), ("$address", (int)module.Address), ("$code", fault.Code),
                ("$status", (int)fault.Status), ("$detailStatus", fault.DetailStatus.ToString()),
                ("$problem", fault.DetailProblem), ("$detail", detail), ("$hex", Hex(fault.RawDetail)));
        }
    }

    private void Remember(SqliteConnection c, long vehicleId, ModuleScan module)
    {
        if (module.Status != ResultStatus.Ok)
        {
            return;
        }

        var id = module.Identification;
        c.Execute(
            """
            INSERT INTO module(vehicle_id, address, sgbd, part_number, variant_index, family, production_date,
                coding_index, hardware, supplier, software, first_seen, last_seen)
            VALUES ($vehicle, $address, $sgbd, $part, $index, $family, $date, $coding, $hardware, $supplier,
                $software, $now, $now)
            ON CONFLICT(vehicle_id, address) DO UPDATE SET sgbd = $sgbd, part_number = $part, variant_index = $index,
                family = $family, production_date = $date, coding_index = $coding, hardware = $hardware,
                supplier = $supplier, software = $software, last_seen = $now
            """,
            ("$vehicle", vehicleId), ("$address", (int)module.Address), ("$sgbd", module.Sgbd),
            ("$part", id?.PartNumber), ("$index", id?.VariantIndex), ("$family", id?.Family),
            ("$date", id?.ProductionDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
            ("$coding", (int?)id?.CodingIndex), ("$hardware", (int?)id?.HardwareVersion), ("$supplier", (int?)id?.Supplier),
            ("$software", id is null ? null : string.Join(' ', id.SoftwareVersions)), ("$now", time.GetUtcNow().Stamp()));
    }

    private static List<ModuleScan> ReadModules(SqliteConnection c, long scanId, CarModel model)
    {
        var faults = c.Query(
            """
            SELECT address, code, status, detail_status, detail_problem, detail_json, detail_hex
            FROM fault WHERE scan_id = $scan ORDER BY id
            """,
            r =>
            {
                var code = r.GetInt32(1);
                var status = (byte)r.GetInt64(2);
                var detail = r.TextOrNull(5) is { } json
                    ? JsonSerializer.Deserialize<StoredDetail>(json, LogStore.JsonOptions)
                    : null;
                var address = (byte)r.GetInt64(0);
                return (Address: address, Fault: new ScannedFault(code, status)
                {
                    DetailStatus = Enum.Parse<ResultStatus>(r.GetString(3)),
                    DetailProblem = r.TextOrNull(4),
                    Detail = detail is null ? null : new FaultDetail(code, new FaultStatus(status, model.ProtocolOf(address)),
                        detail.Extended ?? detail.Symptom,
                        detail.PCode, detail.Frequency, detail.Counter, detail.Records)
                    {
                        Urgency = detail.Urgency,
                    },
                    RawDetail = r.TextOrNull(6) is { } hex ? Convert.FromHexString(hex) : null,
                });
            },
            ("$scan", scanId)).ToLookup(f => f.Address, f => f.Fault);

        return c.Query(
            """
            SELECT address, status, problem, sgbd, immature, identification_json, identification_hex, faults_status,
                faults_problem, faults_read, info_status, info_json, intervals_status, intervals_problem, intervals_json
            FROM scan_module WHERE scan_id = $scan ORDER BY address
            """,
            r =>
            {
                var address = (byte)r.GetInt64(0);
                return new ModuleScan(address)
                {
                    Protocol = model.ProtocolOf(address),
                    Status = Enum.Parse<ResultStatus>(r.GetString(1)),
                    Problem = r.TextOrNull(2),
                    Sgbd = r.TextOrNull(3),
                    Immature = r.GetInt64(4) != 0,
                    Identification = r.TextOrNull(5) is { } id
                        ? JsonSerializer.Deserialize<Identification>(id, LogStore.JsonOptions)
                        : null,
                    RawIdentification = r.TextOrNull(6) is { } hex ? Convert.FromHexString(hex) : null,
                    FaultsStatus = Enum.Parse<ResultStatus>(r.GetString(7)),
                    FaultsProblem = r.TextOrNull(8),
                    Faults = r.GetInt64(9) != 0 ? [.. faults[address]] : null,
                    InfoStatus = Enum.Parse<ResultStatus>(r.GetString(10)),
                    Info = r.TextOrNull(11) is { } info
                        ? [.. JsonSerializer.Deserialize<int[][]>(info, LogStore.JsonOptions)!
                            .Select(e => new FaultEntry(e[0], new FaultStatus((byte)e[1], model.ProtocolOf(address))))]
                        : null,
                    IntervalsStatus = r.TextOrNull(12) is { } status ? Enum.Parse<ResultStatus>(status) : null,
                    IntervalsProblem = r.TextOrNull(13),
                    Intervals = r.TextOrNull(14) is { } intervals
                        ? JsonSerializer.Deserialize<List<ServiceInterval>>(intervals, LogStore.JsonOptions)
                        : null,
                };
            },
            ("$scan", scanId));
    }

    private static List<byte>? Scope(string? text) =>
        text?.Split(',').Select(a => byte.Parse(a, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToList();

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, LogStore.JsonOptions);

    private static string? Hex(byte[]? data) => data is null ? null : Convert.ToHexString(data);
}
