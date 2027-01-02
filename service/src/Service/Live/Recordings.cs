using System.Buffers.Binary;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Live;

public sealed record RecordingChannel(string Parameter, string? Unit, string Label);

public sealed record RecordingMarker(long TimeMs, string Label);

public sealed record RecordingSummary(
    long Id, string Name, DateTimeOffset StartedAt, DateTimeOffset? StoppedAt, string Sgbd, int Channels,
    int Samples, long DurationMs, int Markers);

/// <param name="Car">De qué coche es: se puede estar viendo otro.</param>
public sealed record RecordingDetail(
    RecordingSummary Summary, CarView Car, IReadOnlyList<RecordingChannel> Channels, IReadOnlyList<RecordingMarker> Markers);

/// <param name="TimeMs">Milisegundos desde el inicio.</param>
/// <param name="Values">En el orden de los canales; NaN si no hubo dato.</param>
public sealed record StoredSample(long TimeMs, float[] Values);

public sealed class RecordingStore(Database database, CarSelection cars)
{
    public long Create(long vehicleId, string name, DateTimeOffset startedAt, string sgbd,
        IReadOnlyList<RecordingChannel> channels) => database.Write(c =>
    {
        var id = c.Insert(
            "INSERT INTO recording(vehicle_id, name, started_at, sgbd) VALUES ($vehicle, $name, $started, $sgbd)",
            ("$vehicle", vehicleId), ("$name", name), ("$started", startedAt.Stamp()), ("$sgbd", sgbd));
        var position = 0;
        foreach (var channel in channels)
        {
            c.Execute(
                "INSERT INTO channel(recording_id, position, parameter, unit, label) VALUES ($id, $position, $p, $unit, $label)",
                ("$id", id), ("$position", position++), ("$p", channel.Parameter), ("$unit", channel.Unit),
                ("$label", channel.Label));
        }

        return id;
    });

    public void Add(long id, IReadOnlyList<StoredSample> samples) => database.Write(c =>
    {
        foreach (var sample in samples)
        {
            c.Execute("INSERT INTO sample(recording_id, t_ms, vals) VALUES ($id, $t, $vals)",
                ("$id", id), ("$t", sample.TimeMs), ("$vals", Pack(sample.Values)));
        }
    });

    public void Mark(long id, long timeMs, string label) => database.Write(c => c.Execute(
        "INSERT INTO marker(recording_id, t_ms, label) VALUES ($id, $t, $label)",
        ("$id", id), ("$t", timeMs), ("$label", label)));

    public void Stop(long id, DateTimeOffset at) => database.Write(c => c.Execute(
        "UPDATE recording SET stopped_at = $at WHERE id = $id", ("$at", at.Stamp()), ("$id", id)));

    /// <summary>Cierra las que quedaron abiertas porque el programa se interrumpió.</summary>
    public int CloseDangling()
    {
        var open = database.Read(c => c.Query(
            """
            SELECT r.id, r.started_at, (SELECT MAX(s.t_ms) FROM sample s WHERE s.recording_id = r.id)
            FROM recording r WHERE r.stopped_at IS NULL
            """,
            r => (Id: r.GetInt64(0), Started: r.Time(1), Last: r.LongOrNull(2) ?? 0)));
        foreach (var recording in open)
        {
            Stop(recording.Id, recording.Started.AddMilliseconds(recording.Last));
        }

        return open.Count;
    }

    private const string SummarySql = """
        SELECT r.id, r.name, r.started_at, r.stopped_at, r.sgbd,
            (SELECT COUNT(*) FROM channel c WHERE c.recording_id = r.id),
            (SELECT COUNT(*) FROM sample s WHERE s.recording_id = r.id),
            (SELECT MAX(s.t_ms) FROM sample s WHERE s.recording_id = r.id),
            (SELECT COUNT(*) FROM marker m WHERE m.recording_id = r.id)
        FROM recording r
        """;

    private static RecordingSummary Summary(Microsoft.Data.Sqlite.SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.Time(2), r.IsDBNull(3) ? null : r.Time(3), r.GetString(4), r.GetInt32(5),
        r.GetInt32(6), r.LongOrNull(7) ?? 0, r.GetInt32(8));

    /// <summary>Las del modelo elegido.</summary>
    public IReadOnlyList<RecordingSummary> List() => database.Read(c => c.Query(
        SummarySql + " JOIN vehicle v ON v.id = r.vehicle_id WHERE v.model = $model ORDER BY r.id DESC LIMIT 200",
        Summary, ("$model", cars.Current.Id)));

    public RecordingDetail? Get(long id) => database.Read(c =>
    {
        if (c.Query(SummarySql + " WHERE r.id = $id", Summary, ("$id", id)) is not [var summary])
        {
            return null;
        }

        var car = c.Query("SELECT v.model FROM recording r JOIN vehicle v ON v.id = r.vehicle_id WHERE r.id = $id",
            r => CarView.From(ScanStore.Model(r.GetString(0))), ("$id", id))[0];
        var channels = c.Query(
            "SELECT parameter, unit, label FROM channel WHERE recording_id = $id ORDER BY position",
            r => new RecordingChannel(r.GetString(0), r.TextOrNull(1), r.GetString(2)), ("$id", id));
        var markers = c.Query("SELECT t_ms, label FROM marker WHERE recording_id = $id ORDER BY t_ms",
            r => new RecordingMarker(r.GetInt64(0), r.GetString(1)), ("$id", id));
        return new RecordingDetail(summary, car, channels, markers);
    });

    public IReadOnlyList<StoredSample> Samples(long id, long fromMs, long toMs) => database.Read(c => c.Query(
        "SELECT t_ms, vals FROM sample WHERE recording_id = $id AND t_ms BETWEEN $from AND $to ORDER BY t_ms",
        r => new StoredSample(r.GetInt64(0), Unpack((byte[])r.GetValue(1))),
        ("$id", id), ("$from", fromMs), ("$to", toMs)));

    /// <summary>El valor más alto de un parámetro en las grabaciones de un coche, o null si no se ha grabado.</summary>
    public double? Highest(long vehicleId, string parameter) => database.Read(c => c.Query(
        """
        SELECT c.position, s.vals FROM recording r JOIN channel c ON c.recording_id = r.id AND c.parameter = $parameter
        JOIN sample s ON s.recording_id = r.id WHERE r.vehicle_id = $vehicle
        """,
        r => (double)Unpack((byte[])r.GetValue(1))[r.GetInt32(0)],
        ("$vehicle", vehicleId), ("$parameter", parameter))
        .Where(double.IsFinite).Select(v => (double?)v).Max());

    public bool Delete(long id) => database.Write(c =>
        c.Execute("DELETE FROM recording WHERE id = $id", ("$id", id)) > 0);

    private static byte[] Pack(float[] values)
    {
        var bytes = new byte[values.Length * sizeof(float)];
        for (var i = 0; i < values.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), values[i]);
        }

        return bytes;
    }

    private static float[] Unpack(byte[] bytes)
    {
        var values = new float[bytes.Length / sizeof(float)];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * sizeof(float)));
        }

        return values;
    }
}
