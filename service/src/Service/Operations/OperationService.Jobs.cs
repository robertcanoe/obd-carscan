using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Operations;

/// <content>Lo que comparten la preparación y la ejecución.</content>
public sealed partial class OperationService
{
    /// <summary>Relee un módulo como un reintento de escaneo, petición a petición, y lo guarda.</summary>
    private sealed class ModuleReread(OperationService service, IDiagnosisSource source, string vin, byte address)
    {
        private readonly Scanner _scanner = new(source, service._session.Model, service._profile.Store, service._time);
        private IEnumerator<ScanProgress>? _steps;

        /// <summary>Null si no se ha podido guardar.</summary>
        public long? ScanId { get; private set; }

        public ModuleScan? Module { get; private set; }

        /// <returns>True cuando ha terminado.</returns>
        public bool Step()
        {
            _steps ??= _scanner.Run(_ => [], only: [address]).GetEnumerator();
            if (_steps.MoveNext())
            {
                return false;
            }

            var result = _scanner.Result! with { Vin = vin, Voltage = service._session.Snapshot.Voltage };
            Module = result.Modules.FirstOrDefault(m => m.Address == address);
            try
            {
                ScanId = service._scans.Save(result)?.Id;
            }
            catch (SqliteException)
            {
                // Lo leído vale igual para decir en qué quedó; quien necesite la copia mira si se guardó.
            }

            return true;
        }
    }

    private abstract class OperationJob(OperationService service, string kind) : WorkerJob(kind, JobPriority.Write)
    {
        private IDisposable? _pause;

        protected OperationService Service => service;

        /// <summary>La conexión con la que empezó; si cambia, la operación no sigue.</summary>
        protected IDiagnosisSource? Source { get; private set; }

        protected bool SameConnection => Source is not null && service._session.Source == Source;

        protected bool Start(string activity)
        {
            Source = service._session.Source;
            _pause = service._telemetry.Pause();
            service._session.SetActivity(activity);
            return Source is not null;
        }

        protected void Progress(byte address, string step) =>
            service._hub.Publish("operation.progress", new OperationProgress(ClearFaults, address, step));

        protected void Release()
        {
            _pause?.Dispose();
            service._session.SetActivity(null);
            lock (service._gate)
            {
                if (service._job == this)
                {
                    service._job = null;
                }
            }

            service._hub.Publish("operation.done", new { });
        }
    }
}
