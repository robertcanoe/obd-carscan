using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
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

    /// <summary>Cada cuánto se vuelve a comprobar, durante un escaneo, que el coche sigue parado.</summary>
    private static readonly TimeSpan CheckMotionEvery = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private ScanJob? _job;

    /// <summary>El escaneo en curso o uno nuevo (nunca dos a la vez).</summary>
    /// <param name="only">Para reintentar solo algunos módulos.</param>
    /// <param name="stoppedConfirmed">
    /// El usuario ha dicho que el coche está parado. Solo cuenta si el motor no da la velocidad.
    /// </param>
    public string Start(IReadOnlyCollection<byte>? only = null, bool stoppedConfirmed = false)
    {
        lock (_gate)
        {
            if (_job is { Finished: false, CancelRequested: false } running)
            {
                return running.Id;
            }

            _job = new ScanJob(this, only, stoppedConfirmed);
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

    /// <summary>Guarda un escaneo y apunta las variantes identificadas y de qué coche son.</summary>
    /// <returns>Null si no hay nada que guardar: un escaneo sin ningún módulo no dice nada del coche.</returns>
    public SavedScan? Save(ScanResult? result)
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

        var saved = store.Save(result, session.Vehicle?.Id);
        session.Recognize(store.Vehicle(saved.VehicleId));
        return saved;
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

    private sealed class ScanJob(ScanService service, IReadOnlyCollection<byte>? only, bool stoppedConfirmed)
        : WorkerJob(JobKind, JobPriority.Scan)
    {
        private const int UnreadableSpeeds = 2;

        private Scanner? _scanner;
        private IEnumerator<ScanProgress>? _steps;
        private IDiagnosisSource? _source;
        private DateTimeOffset _checkedAt;
        private int _speedFailures;
        private bool _byUser;
        private double? _voltage;

        public bool Finished { get; private set; }

        public override bool Step()
        {
            if (_source is null)
            {
                _source = service.Source();
                return _source is null ? Done(null, "No hay conexión con el cable.") : CheckBeforeStarting();
            }

            if (service.Source() != _source)
            {
                return Lost();
            }

            if (_steps is null)
            {
                _scanner = new Scanner(_source, service.Session.Model, service.Store(), service.Time);
                _steps = _scanner.Run(service.KnownAddresses, only).GetEnumerator();
                service.Activity("Escaneando");
                service.Audit("escaneo iniciado", new { trabajo = Id, paradoSegunUsuario = _byUser });
            }

            // La comprobación va en su propio paso, para que cancelar nunca espere a dos peticiones seguidas.
            var sinceCheck = service.Time.GetUtcNow() - _checkedAt;
            if (sinceCheck >= CheckMotionEvery || sinceCheck < TimeSpan.Zero)
            {
                return CheckWhileScanning();
            }

            if (_steps.MoveNext())
            {
                service.Progress(Id, _steps.Current);
                return false;
            }

            // Si el cable ha caído, el motivo es el de la conexión, y no el de la última petición.
            return !_scanner!.Result!.Complete && service.Source() != _source ? Lost() : Done(_scanner.Result, null);
        }

        /// <summary>
        /// Solo se escanea con el coche parado: porque lo dice el motor o, si no da la velocidad, porque lo dice el usuario.
        /// </summary>
        private bool CheckBeforeStarting()
        {
            _checkedAt = service.Time.GetUtcNow();
            var speed = ReadEssentials();
            if (service.Session.Motion == Motion.Moving)
            {
                return Done(null, "El coche se está moviendo: el escaneo se hace parado.");
            }

            if (speed is null)
            {
                if (!stoppedConfirmed)
                {
                    return Done(null, $"{service.EngineName} no da la velocidad: no se puede comprobar que el coche está parado.",
                        needsConfirmation: true);
                }

                _byUser = true;
                service.Session.ConfirmStopped(this);
            }

            return false;
        }

        private bool CheckWhileScanning()
        {
            _checkedAt = service.Time.GetUtcNow();
            var speed = ReadEssentials(once: _byUser);
            if (speed > 0)
            {
                return Interrupt("El coche se ha puesto en marcha: se ha parado el escaneo.");
            }

            // Si lo confirmó el usuario ya se sabía que el motor no la daba.
            _speedFailures = speed is null && !_byUser ? _speedFailures + 1 : 0;
            return _speedFailures >= UnreadableSpeeds
                && Interrupt($"{service.EngineName} ha dejado de dar la velocidad: no consta que el coche siga parado.");
        }

        private double? ReadEssentials(bool once = false)
        {
            var speed = service.Session.ReadEssentials(once);
            // La más baja: con poca batería, las centralitas pueden apuntar averías que no son reales.
            if (service.Session.Snapshot.Voltage is { } volts && !(volts >= _voltage))
            {
                _voltage = volts;
            }

            return speed;
        }

        private bool Interrupt(string reason) => Done(_scanner!.Finish(complete: false, reason), reason);

        /// <summary>Lo leído hasta aquí se guarda como incompleto: lo que falta no se ha leído, y no es que esté bien.</summary>
        private bool Lost()
        {
            var why = service.Session.Snapshot.Problem ?? "Se ha cerrado la conexión.";
            var kept = _scanner?.Finish(complete: false, why);
            return Done(kept, kept is { Modules.Count: > 0 }
                ? $"{why} Lo leído hasta ese momento está guardado."
                : why);
        }

        public override void Cancelled() => Done(_scanner?.Finish(complete: false, "Escaneo cancelado."), "Escaneo cancelado.");

        public override void Failed(Exception error)
        {
            var reason = error is MotionInterlockException ? error.Message : "Error interno.";
            Done(_scanner?.Finish(complete: false, reason),
                error is MotionInterlockException ? reason : $"Error interno: {error.Message}");
        }

        private bool Done(ScanResult? result, string? problem, bool needsConfirmation = false)
        {
            if (Finished)
            {
                return true;
            }

            Finished = true;
            _steps?.Dispose();
            service.Completed(Id, result is null ? null : result with { Voltage = _voltage }, problem, needsConfirmation);
            return true;
        }
    }

    private DiagnosisSession Session => session;

    private IDiagnosisSource? Source() => session.Source;

    private IVariantTables? Store() => profile.For(session.Model);

    private string EngineName => session.Model.EngineNameFirst;

    private TimeProvider Time => time;

    /// <summary>
    /// Los módulos que ya contestaron en ese coche; si no se sabe cuál es, en el último. Lo que llevaba otro no se echa en
    /// falta.
    /// </summary>
    private byte[] KnownAddresses(string? vin) =>
        (vin is null ? store.CurrentVehicle() : store.Vehicle(vin)) is { } vehicle
            ? [.. store.Modules(vehicle.Id).Select(m => (byte)m.Address)]
            : [];

    private void Activity(string? activity) => session.SetActivity(activity);

    private void Audit(string kind, object detail) => log.Audit(kind, detail);

    private void Progress(string jobId, ScanProgress progress) => hub.Publish("scan.progress", new
    {
        jobId,
        progress.Module,
        progress.Modules,
        address = (int?)progress.Address,
        progress.Step,
    });

    /// <param name="needsConfirmation">Se puede escanear si el usuario confirma que el coche está parado.</param>
    private void Completed(string jobId, ScanResult? result, string? problem, bool needsConfirmation)
    {
        long? scanId = null;
        string? lost = null;
        try
        {
            scanId = Save(result)?.Id;
        }
        catch (SqliteException e)
        {
            lost = $"No se ha podido guardar lo leído: {e.Message}";
        }

        session.SetActivity(null);
        log.Audit("escaneo terminado",
            new
            {
                trabajo = jobId,
                escaneo = scanId,
                completo = result?.Complete ?? false,
                motivo = lost ?? problem ?? result?.Problem,
            });
        hub.Publish("scan.done", new
        {
            jobId,
            scanId,
            complete = lost is null && (result?.Complete ?? false),
            problem = lost ?? problem ?? result?.Problem,
            needsStoppedConfirmation = needsConfirmation,
        });
    }
}
