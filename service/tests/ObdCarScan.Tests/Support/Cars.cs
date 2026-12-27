using Microsoft.Extensions.Logging.Abstractions;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Tests.Support;

internal static class Cars
{
    /// <summary>El coche elegido en esa base de datos: el E90 mientras no se cambie.</summary>
    public static CarSelection In(Database database) =>
        new(new SettingsStore(database), new LogStore(database, TimeProvider.System, NullLogger<LogStore>.Instance));

    public static ScanStore Scans(Database database) => new(database, TimeProvider.System, In(database));
}
