using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Settings;

/// <summary>Una comprobación del hito 2 y lo que la respalda.</summary>
/// <param name="Evidence">La lectura guardada en la que se apoyaría ahora, o null si todavía no la hay.</param>
/// <param name="Missing">Qué hay que hacer antes de poder declararla, si falta la lectura.</param>
public sealed record CheckEvidence(Evidence? Evidence, string? Missing);

/// <summary>Busca en las lecturas guardadas de un coche las que respaldan cada comprobación del hito 2.</summary>
public sealed class CarChecks(Database database)
{
    private const byte Lights = 0x72;

    public CheckEvidence Intervals(long vehicleId) => Found(
        Latest(
            """
            SELECT s.id, s.started_at, group_concat(m.address) FROM scan s JOIN scan_module m ON m.scan_id = s.id
            WHERE s.vehicle_id = $vehicle AND m.intervals_status = 'Ok' AND m.intervals_json <> '[]'
            GROUP BY s.id ORDER BY s.id DESC LIMIT 1
            """,
            vehicleId,
            text => "Intervalos de " + string.Join(", ", text.Split(',')
                .Select(a => CarModel.E90.Module(byte.Parse(a, System.Globalization.CultureInfo.InvariantCulture)).ShortName))),
        "Falta un escaneo de este coche con los intervalos de servicio leídos.");

    public CheckEvidence Scan(long vehicleId) => Found(
        Latest(
            """
            SELECT s.id, s.started_at, (SELECT COUNT(*) FROM scan_module m WHERE m.scan_id = s.id AND m.faults_read = 1)
                || ' módulos y ' || (SELECT COUNT(*) FROM fault f WHERE f.scan_id = s.id) || ' averías'
            FROM scan s WHERE s.vehicle_id = $vehicle AND s.complete = 1 AND s.scope IS NULL ORDER BY s.id DESC LIMIT 1
            """,
            vehicleId, text => text),
        "Falta un escaneo completo de este coche.");

    public CheckEvidence EngineCodes(long vehicleId) => Found(
        Latest(
            """
            SELECT s.id, s.started_at, group_concat(printf('%04X', f.code), ', ') FROM scan s JOIN fault f ON f.scan_id = s.id
            WHERE s.vehicle_id = $vehicle AND f.address = $engine AND json_extract(f.detail_json, '$.pCode') > 0
            GROUP BY s.id ORDER BY s.id DESC LIMIT 1
            """,
            vehicleId, text => $"Averías de la DDE con código P: {text}"),
        "Falta una lectura de este coche con alguna avería de la DDE que tenga código P.");

    /// <summary>
    /// La prueba de la bombilla: una avería del FRM que estaba presente en una lectura y dejó de estarlo en otra posterior.
    /// </summary>
    public CheckEvidence LampTest(long vehicleId)
    {
        var reads = database.Read(c => c.Query(
            """
            SELECT s.id, s.started_at, f.code, f.status FROM scan s
            JOIN scan_module m ON m.scan_id = s.id AND m.address = $lights AND m.faults_read = 1
            LEFT JOIN fault f ON f.scan_id = s.id AND f.address = m.address
            WHERE s.vehicle_id = $vehicle ORDER BY s.id
            """,
            r => (Scan: r.GetInt64(0), At: r.Time(1), Code: r.LongOrNull(2), Status: r.LongOrNull(3)),
            ("$vehicle", vehicleId), ("$lights", (int)Lights)));
        Evidence? found = null;
        var seen = new Dictionary<long, long>();
        foreach (var read in reads.GroupBy(r => (r.Scan, r.At)))
        {
            var present = read.Where(r => r.Status is { } status && new FaultStatus((byte)status).IsPresent)
                .Select(r => r.Code!.Value).ToHashSet();
            foreach (var (code, scan) in seen.Where(s => !present.Contains(s.Key)).ToList())
            {
                found = new Evidence(read.Key.Scan, read.Key.At,
                    $"{code:X4} presente en la lectura n.º {scan} y ausente en la n.º {read.Key.Scan}");
                seen.Remove(code);
            }

            foreach (var code in present)
            {
                seen[code] = read.Key.Scan;
            }
        }

        return Found(found, "Falta leer el FRM con la bombilla quitada (avería presente) y otra vez al ponerla (ya no).");
    }

    /// <summary>Si la lectura sigue guardada y es de ese coche: tras restaurar una copia, un número puede ser otra cosa.</summary>
    public bool Exists(Evidence evidence, string vin) => database.Read(c => c.Query(
        "SELECT 1 FROM scan s JOIN vehicle v ON v.id = s.vehicle_id WHERE s.id = $id AND s.started_at = $at AND v.vin = $vin",
        _ => 1, ("$id", evidence.ScanId), ("$at", evidence.At.Stamp()), ("$vin", vin))).Count > 0;

    private static CheckEvidence Found(Evidence? evidence, string missing) =>
        evidence is null ? new(null, missing) : new(evidence, null);

    private Evidence? Latest(string sql, long vehicleId, Func<string, string> describe) => database.Read(c => c.Query(
        sql, r => new Evidence(r.GetInt64(0), r.Time(1), describe(r.GetString(2))),
        sql.Contains("$engine", StringComparison.Ordinal)
            ? [("$vehicle", vehicleId), ("$engine", (int)KwpRequests.EngineAddress)]
            : [("$vehicle", vehicleId)])).FirstOrDefault();
}
