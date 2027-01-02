using System.Runtime.InteropServices;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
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
        var model = cars.Current;
        var engine = views.Inventory().Modules.FirstOrDefault(m => m.Address == model.EngineAddress)?.Sgbd;
        return ConnectionReport.Write(new ConnectionFacts(
            model, time.GetUtcNow(), database.Origin, Computer(), !writes.IsOpen, profile.Store is not null,
            Describe(session.Snapshot, model.Cable.Word()), session.Snapshot.Adapter, ports.Scan(),
            [.. checks.Recent().Where(c => c.Result.Kind == model.Cable)], Repeated(), views.Inventory().Modules,
            car is null ? [] : scans.List(RecentScans, car.Id), log.RequestCounts(model), log.Failures(model, RecentFailures),
            engine is null ? new Dictionary<string, DateTimeOffset>() : catalog.Validated(car?.Vin, engine)));
    }

    private static string Computer() => OperatingSystem.IsLinux()
        ? $"{RuntimeInformation.OSDescription}, núcleo {Environment.OSVersion.Version}"
        : RuntimeInformation.OSDescription;

    /// <param name="thing">Con qué se conecta ese coche: «cable» o «adaptador».</param>
    private static string Describe(SessionSnapshot session, string thing) => session.State switch
    {
        ConnectionState.Connected => "Conectado con el coche.",
        ConnectionState.CarSilent => "El coche no contesta.",
        ConnectionState.CableReady => $"El {thing} está en el USB, sin respuesta del coche.",
        ConnectionState.CableBlocked => $"El {thing} no se puede abrir.",
        _ => session.WantsConnection ? $"Sin {thing}." : "Sin conectar.",
    } + (session.Problem is null ? "" : $" {session.Problem}");
}
