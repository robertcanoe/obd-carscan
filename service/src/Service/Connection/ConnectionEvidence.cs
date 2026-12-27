using System.Runtime.InteropServices;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Cable;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Reports;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Connection;

/// <summary>Las pruebas de que se lee bien en un coche. Todas salen de lo medido y guardado: el usuario no marca nada.</summary>
public sealed class ConnectionEvidence(
    IPortScanner ports, DiagnosisSession session, CableCheckStore checks, ScanStore scans, DiagnosisViews views,
    CatalogService catalog, ProfileManager profile, Database database, WriteLock writes, LogStore log, CarSelection cars,
    TimeProvider time)
{
    private const int RecentScans = 15;
    private const int RecentFailures = 40;

    /// <summary>El coche conectado o, si no lo hay, el último leído.</summary>
    private VehicleRecord? Car => session.Vehicle ?? scans.CurrentVehicle();

    public RepeatedReading Repeated() => RepeatedReading.Of(scans, Car?.Id);

    public string Report()
    {
        var car = Car;
        var engine = views.Inventory().Modules.FirstOrDefault(m => m.Address == KwpRequests.EngineAddress)?.Sgbd;
        return ConnectionReport.Write(new ConnectionFacts(
            cars.Current, time.GetUtcNow(), database.Origin, Computer(), !writes.IsOpen, profile.Store is not null, Describe(session.Snapshot),
            ports.Scan(), checks.Recent(), Repeated(), views.Inventory().Modules,
            car is null ? [] : scans.List(RecentScans, car.Id), log.RequestCounts(), log.Failures(RecentFailures),
            engine is null ? new Dictionary<string, DateTimeOffset>() : catalog.Validated(car?.Vin, engine)));
    }

    private static string Computer() => OperatingSystem.IsLinux()
        ? $"{RuntimeInformation.OSDescription}, núcleo {Environment.OSVersion.Version}"
        : RuntimeInformation.OSDescription;

    private static string Describe(SessionSnapshot session) => session.State switch
    {
        ConnectionState.Connected => "Conectado con el coche.",
        ConnectionState.CarSilent => "El coche no contesta.",
        ConnectionState.CableReady => "Cable en el USB, sin respuesta del coche.",
        ConnectionState.CableBlocked => "El cable no se puede abrir.",
        _ => session.WantsConnection ? "Sin cable." : "Sin conectar.",
    } + (session.Problem is null ? "" : $" {session.Problem}");
}
