using System.Security.Cryptography;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;

namespace ObdCarScan.Service.Operations;

/// <content>Preparar: qué coche es, copia completa y condiciones durante la observación.</content>
public sealed partial class OperationService
{
    private sealed class PrepareJob(OperationService service, byte address)
        : OperationJob(service, "preparar borrado de averías")
    {
        private readonly TaskCompletionSource<PreparedOperation> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<CarState> _observed = [];
        private string? _vin;
        private ModuleReread? _copy;
        private ModuleScan? _module;
        private DateTimeOffset _windowStart;

        public Task<PreparedOperation> Completion => _completion.Task;

        public override bool Step()
        {
            if (Source is null && !Start("Preparando el borrado de averías"))
            {
                return Fail("No hay conexión con el cable.");
            }

            if (!SameConnection)
            {
                return Fail("Se cerró la conexión.");
            }

            return _vin is null ? Identify() : _module is null ? Copy() : Observe();
        }

        public override void Cancelled() => Fail("Se ha cancelado la preparación.");

        public override void Failed(Exception error) => Fail(
            error is PolicyViolationException ? error.Message : $"Error interno: {error.Message}");

        /// <summary>Que sea el coche que se cree: el bastidor se lee otra vez, ahora.</summary>
        private bool Identify()
        {
            Progress(address, "Comprobando qué coche es");
            var vin = Source!.ReadVin();
            if (!vin.IsOk)
            {
                return Fail($"No se ha podido leer el bastidor: sin saber qué coche es no se borra nada. {vin.Problem}");
            }

            if (vin.Value != Service._session.Vehicle?.Vin)
            {
                return Fail("El bastidor no es el del coche escaneado. Vuelve a escanear.");
            }

            _vin = vin.Value;
            _copy = new ModuleReread(Service, Source!, _vin!, address);
            return false;
        }

        /// <summary>La lectura previa que exige T-502, guardada como un reintento del módulo.</summary>
        private bool Copy()
        {
            Progress(address, "Guardando la copia de las averías");
            if (!_copy!.Step())
            {
                return false;
            }

            if (_copy.Module is not { Status: ResultStatus.Ok, Faults: { } faults, RawIdentification: not null } module)
            {
                return Fail("No se han podido leer las averías: sin copia previa no se borra nada.");
            }

            if (_copy.ScanId is null)
            {
                return Fail("No se ha podido guardar la copia de las averías: sin ella no se borra nada.");
            }

            if (faults.Count == 0)
            {
                return Fail("No hay averías que borrar.");
            }

            // Lo que se borra no se recupera: la copia tiene que llevar también el detalle de cada una.
            if (faults.Where(f => f.DetailStatus != ResultStatus.Ok).Select(f => f.Code.ToString("X4")).ToList()
                is { Count: > 0 } incomplete)
            {
                return Fail($"No se ha podido leer el detalle de {string.Join(", ", incomplete)}: la copia estaría incompleta " +
                    "y no se borra nada.");
            }

            var decision = Service._policy.Check(
                address, KwpRequests.ClearFaults, Addressing.Physical, Service._session.VariantAt(address));
            if (!decision.Allowed)
            {
                return Fail(decision.Reason);
            }

            _module = module;
            _windowStart = Service._time.GetUtcNow();
            return false;
        }

        /// <summary>Tensión estable, motor y coche parados durante toda la observación.</summary>
        private bool Observe()
        {
            var (state, problem) = Service.ReadState(Source!);
            if (state is null)
            {
                return Fail(problem!);
            }

            _observed.Add(state);
            var elapsed = Service._time.GetUtcNow() - _windowStart;
            if (elapsed < TimeSpan.Zero)
            {
                return Fail("Ha cambiado la hora del ordenador: vuelve a empezar.");
            }

            var window = Service._options.VoltageWindow;
            var done = elapsed >= window;
            var conditions = CarConditions.Evaluate(_observed, done ? window : null);
            var met = conditions.All(c => c.Met);
            if (met && !done)
            {
                Progress(address, $"Comprobando la tensión ({(int)elapsed.TotalSeconds} de {window.TotalSeconds:0} s)");
                NotBefore = Service._time.GetUtcNow() + Service._options.VoltageSampling;
                return false;
            }

            return Complete(conditions, met);
        }

        private bool Complete(IReadOnlyList<OperationCondition> car, bool ready)
        {
            if (CancelRequested)
            {
                return Fail("Se ha cancelado la preparación.");
            }

            var copyId = _copy!.ScanId!.Value;
            var faults = _module!.Faults!.Select(f =>
            {
                var (text, original) = Service._views.FaultName(_module, f);
                return new OperationFault(f.Code, f.Code.ToString("X4"), text, original, new FaultStatus(f.Status).IsPresent);
            }).ToList();
            IReadOnlyList<OperationCondition> conditions =
            [
                new("car", $"Es el coche escaneado (bastidor {Vin.Mask(_vin!)})", true),
                new("copy", $"Copia de las averías y de su detalle guardada (lectura n.º {copyId})", true),
                .. car,
            ];
            var confirmations = Service.FirstOnImportant(_vin!, address)
                ? [.. ClearConfirmations, FirstOnImportantModule]
                : ClearConfirmations;
            string? key = null;
            DateTimeOffset? expires = null;
            if (ready)
            {
                key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                expires = Service._time.GetUtcNow() + Service._options.OperationKeyLifetime;
                lock (Service._gate)
                {
                    // Cancel() marca el trabajo con este mismo cerrojo: una clave cancelada no llega a guardarse.
                    if (!CancelRequested)
                    {
                        Service._pending =
                            new Pending(key, expires.Value, Source!, _vin!, _module, copyId, faults, confirmations);
                    }
                }
            }

            Release();
            Service._log.Audit(ready ? "borrado de averías preparado" : "borrado de averías no preparado", new
            {
                modulo = address.ToString("X2"),
                copia = copyId,
                condiciones = conditions.Where(c => !c.Met).Select(c => c.Text).ToList(),
            });
            _completion.TrySetResult(new PreparedOperation(
                key, expires, ClearFaults, ClearFaultsTitle, address, CarModel.E90.Module(address).ShortName, ClearEffect,
                conditions, confirmations, faults, copyId));
            return true;
        }

        private bool Fail(string reason)
        {
            Release();
            Service._log.Audit("borrado de averías no preparado", new { modulo = address.ToString("X2"), motivo = reason });
            _completion.TrySetException(new OperationRefusedException(reason));
            return true;
        }
    }
}
