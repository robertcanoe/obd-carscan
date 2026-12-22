using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Scans;

/// <summary>Pide escaneos al trabajador, publica su progreso y guarda el resultado.</summary>
public sealed class ScanService(
    DiagnosisWorker worker, DiagnosisSession session, ProfileManager profile, ScanStore store, ClientHub hub,
    LogStore log, TimeProvider time)
{
    private const string JobKind = "scan";

    private readonly Lock _gate = new();
    private ScanJob? _job;

    /// <summary>El escaneo en curso o uno nuevo (nunca dos a la vez).</summary>
    /// <param name="only">Para reintentar solo algunos módulos.</param>
    public string Start(IReadOnlyCollection<byte>? only = null)
    {
        lock (_gate)
        {
            if (_job is { Finished: false, CancelRequested: false } running)
            {
                return running.Id;
            }

            _job = new ScanJob(this, only);
            worker.Post(_job);
            return _job.Id;
        }
    }

    public bool Running
    {
        get
        {
            lock (_gate)
            {
                return _job is { Finished: false, CancelRequested: false };
            }
        }
    }

    /// <summary>Guarda un escaneo y apunta las variantes identificadas.</summary>
    /// <returns>Null si no hay nada que guardar: un escaneo sin ningún módulo no dice nada del coche.</returns>
    public long? Save(ScanResult? result)
    {
        if (result is not { Modules.Count: > 0 })
        {
            return null;
        }

        foreach (var module in result.Modules)
        {
            if (module.Status == ResultStatus.Ok)
            {
                session.Remember(module.Address, module.Identification, module.Sgbd);
            }
        }

        return store.Save(result);
    }

    public bool Cancel()
    {
        lock (_gate)
        {
            if (_job is not { Finished: false } running)
            {
                return false;
            }

            worker.Cancel(j => j == running);
            return true;
        }
    }

    private sealed class ScanJob(ScanService service, IReadOnlyCollection<byte>? only) : WorkerJob(JobKind, JobPriority.Scan)
    {
        private Scanner? _scanner;
        private IEnumerator<ScanProgress>? _steps;
        private IDiagnosisSource? _source;
        private bool _checked;

        public bool Finished { get; private set; }

        public override bool Step()
        {
            if (_steps is null)
            {
                if (service.Source() is not { } source)
                {
                    return Done(null, "No hay conexión con el cable.");
                }

                // Parado (T-308): se comprueba aquí por si todavía no se había leído la velocidad. En su propio
                // paso, para que cerrar el programa nunca tenga que esperar a dos peticiones seguidas.
                if (!_checked)
                {
                    _checked = true;
                    return service.Speed() > 0
                        ? Done(null, "El coche se está moviendo: el escaneo se hace parado.")
                        : false;
                }

                _source = source;
                _scanner = new Scanner(source, service.Store(), service.Time);
                _steps = _scanner.Run(service.KnownAddresses(), only).GetEnumerator();
                service.Activity("Escaneando");
                service.Audit("escaneo iniciado", Id);
            }

            if (service.Source() != _source)
            {
                return Done(_scanner!.Finish(complete: false, "Se cerró la conexión."), null);
            }

            if (_steps.MoveNext())
            {
                service.Progress(Id, _steps.Current);
                return false;
            }

            return Done(_scanner!.Result!, null);
        }

        public override void Cancelled() => Done(_scanner?.Finish(complete: false, "Escaneo cancelado."), "Escaneo cancelado.");

        public override void Failed(Exception error) =>
            Done(_scanner?.Finish(complete: false, "Error interno."), $"Error interno: {error.Message}");

        private bool Done(ScanResult? result, string? problem)
        {
            if (Finished)
            {
                return true;
            }

            Finished = true;
            _steps?.Dispose();
            service.Completed(Id, result, problem);
            return true;
        }
    }

    private IDiagnosisSource? Source() => session.Source;

    private double? Speed() => session.ReadEssentials();

    private Diagnostics.Profile.ProfileStore? Store() => profile.Store;

    private TimeProvider Time => time;

    private byte[] KnownAddresses() => store.CurrentVehicle() is { } vehicle
        ? [.. store.Modules(vehicle.Id).Select(m => (byte)m.Address)]
        : [];

    private void Activity(string? activity) => session.SetActivity(activity);

    private void Audit(string kind, string jobId) => log.Audit(kind, new { trabajo = jobId });

    private void Progress(string jobId, ScanProgress progress) => hub.Publish("scan.progress", new
    {
        jobId,
        progress.Module,
        progress.Modules,
        address = (int?)progress.Address,
        progress.Step,
    });

    private void Completed(string jobId, ScanResult? result, string? problem)
    {
        var scanId = Save(result);
        session.SetActivity(null);
        log.Audit("escaneo terminado",
            new { trabajo = jobId, escaneo = scanId, completo = result?.Complete ?? false, motivo = problem ?? result?.Problem });
        hub.Publish("scan.done", new
        {
            jobId,
            scanId,
            complete = result?.Complete ?? false,
            problem = problem ?? result?.Problem,
        });
    }
}
