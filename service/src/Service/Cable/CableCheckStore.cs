using System.Text.Json;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Cable;

/// <summary>Las comprobaciones hechas: sirven para ver si un cable empeora o para comparar dos.</summary>
public sealed class CableCheckStore(Database database, TimeProvider time)
{
    public StoredCableCheck Save(CableCheckResult result) => database.Write(c =>
    {
        var at = time.GetUtcNow();
        var id = c.Insert("INSERT INTO cable_check(at, result_json) VALUES ($at, $result)",
            ("$at", at.Stamp()), ("$result", JsonSerializer.Serialize(result, ApiJson.Options)));
        return new StoredCableCheck(id, at, result);
    });

    public IReadOnlyList<StoredCableCheck> Recent(int limit = 10) => database.Read(c => c.Query(
        "SELECT id, at, result_json FROM cable_check ORDER BY id DESC LIMIT $limit",
        r => new StoredCableCheck(r.GetInt64(0), r.Time(1),
            JsonSerializer.Deserialize<CableCheckResult>(r.GetString(2), ApiJson.Options)!),
        ("$limit", limit)));
}
