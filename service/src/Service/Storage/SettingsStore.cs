using System.Text.Json;

namespace ObdCarScan.Service.Storage;

public sealed class SettingsStore(Database database)
{
    public T? Get<T>(string key) => database.Read(c => c.Query(
        "SELECT value FROM setting WHERE key = $key", r => r.GetString(0), ("$key", key))) is [var json]
        ? JsonSerializer.Deserialize<T>(json, LogStore.JsonOptions)
        : default;

    public void Set<T>(string key, T value) => database.Write(c => c.Execute(
        "INSERT INTO setting(key, value) VALUES ($key, $value) ON CONFLICT(key) DO UPDATE SET value = $value",
        ("$key", key), ("$value", JsonSerializer.Serialize(value, LogStore.JsonOptions))));
}
