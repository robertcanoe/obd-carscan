using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Settings;

namespace ObdCarScan.Service.Operations;

/// <content>Ejecutar: comprobar otra vez, enviar una sola petición, releer y decir en qué quedó.</content>
public sealed partial class OperationService
{
    private sealed class ExecuteJob(OperationService service, Pending pending) : OperationJob(service, "borrar averías")
    {
        /// <summary>Cuánto puede tardar el envío desde la última comprobación del coche; después se repite.</summary>
        private static readonly TimeSpan CheckIsFresh = TimeSpan.FromSeconds(3);

        /// <summary>Cuántas veces se repite antes de renunciar: algo va demasiado lento para escribir.</summary>
        private const int MaximumChecks = 3;

        private readonly TaskCompletionSource<OperationResult> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Phase _phase;
        private DateTimeOffset _checkedAt;
        private int _checks;
        private bool _announced;
        private bool _sent;
        private bool _reported;
        private SourceResult<bool>? _write;
        private ModuleReread? _after;

        private enum Phase
        {
            CheckModule,
            CheckFaults,
            CheckConditions,
            Write,
            Reread,
        }

        public Task<OperationResult> Completion => _completion.Task;

        public override bool Step()
        {
            if (Source is null && (!Start("Borrando averías") || Source != pending.Source))
            {
                return Abort("La conexión ha cambiado desde la preparación: vuelve a empezar.");
            }

            if (!_sent && !SameConnection)
            {
                return Abort("Se cerró la conexión.");
            }

            return _phase switch
            {
                Phase.CheckModule => CheckModule(),
                Phase.CheckFaults => CheckFaults(),
                Phase.CheckConditions => CheckConditions(),
                Phase.Write => Write(),
                _ => Reread(),
            };
        }

        public override void Cancelled() => Interrupted("Se ha cancelado.");

        public override void Failed(Exception error) => Interrupted(
            error is PolicyViolationException ? error.Message : $"Error interno: {error.Message}");

        /// <summary>Que siga siendo la misma centralita: el cable podría estar ya en otro coche.</summary>
        private bool CheckModule()
        {
            var identification = Source!.Identify(pending.Address);
            if (identification.Raw?.AsSpan().SequenceEqual(pending.Copy.RawIdentification) != true)
            {
                return Abort("El módulo ya no se identifica como al preparar: vuelve a empezar.");
            }

            _phase = Phase.CheckFaults;
            return false;
        }

        /// <summary>
        /// Desde la copia ha podido aparecer otra avería: se borraría sin que nadie la hubiera visto ni quedara guardada.
        /// </summary>
        private bool CheckFaults()
        {
            var now = Source!.ReadFaults(pending.Address);
            if (!now.IsOk)
            {
                return Abort($"No se ha podido comprobar que las averías sean las de la copia: {now.Problem}");
            }

            var before = pending.Copy.Faults!.Select(f => (f.Code, f.Status)).Order();
            if (!now.Value!.Select(f => (f.Code, f.Status.Raw)).Order().SequenceEqual(before))
            {
                return Abort("Las averías han cambiado desde que se guardó la copia: vuelve a empezar.");
            }

            _phase = Phase.CheckConditions;
            return false;
        }

        /// <summary>Lo último antes de enviar: desde la preparación han podido pasar hasta 60 segundos.</summary>
        private bool CheckConditions()
        {
            _checkedAt = Service._time.GetUtcNow();
            _checks++;
            var (state, problem) = Service.ReadState(Source!);
            if (state is null)
            {
                return Abort(problem!);
            }

            if (CarConditions.Unmet(state) is { } reason)
            {
                return Abort(reason);
            }

            _phase = Phase.Write;
            return false;
        }

        private bool Write()
        {
            var variant = Service._session.VariantAt(pending.Address);
            if (variant?.Sgbd != pending.Copy.Sgbd)
            {
                return Abort("La variante identificada del módulo ha cambiado.");
            }

            var grant = Service._policy.TryGrant(
                pending.Address, KwpRequests.ClearFaults, variant, Service._time.GetUtcNow(), out var decision);
            if (grant is null)
            {
                return Abort(decision.Reason);
            }

            Progress(pending.Address, "Borrando");
            try
            {
                if (!_announced)
                {
                    Service._operations.WillSend(
                        Id, pending.Address, CarModel.E90.Module(pending.Address).ShortName, pending.CopyScanId);
                    _announced = true;
                }
            }
            catch (SqliteException e)
            {
                return Abort($"no se puede anotar la operación en el registro ({e.Message}).");
            }

            // Un disco ocupado o el portátil suspendido pueden separar la comprobación del envío: con lo de antes no se envía,
            // y se vuelve a mirar todo, también que sean el mismo módulo y las mismas averías.
            var sinceCheck = Service._time.GetUtcNow() - _checkedAt;
            if (sinceCheck > CheckIsFresh || sinceCheck < TimeSpan.Zero)
            {
                _phase = Phase.CheckModule;
                return _checks >= MaximumChecks
                    && Abort("no se ha podido comprobar el coche justo antes de enviar; todo va demasiado lento.");
            }

            // Antes de enviar: si algo falla a partir de aquí, no se sabe si la centralita lo hizo.
            _sent = true;
            _phase = Phase.Reread;
            try
            {
                _write = Source!.ClearFaults(grant);
            }
            catch (PolicyViolationException e)
            {
                _sent = false; // La política la ha parado antes de salir.
                return Abort(e.Message);
            }

            NotBefore = Service._time.GetUtcNow() + Service._options.SettleDelay;
            return false;
        }

        private bool Reread()
        {
            if (!SameConnection || _write is { CableFailure: true })
            {
                return Complete(null);
            }

            Progress(pending.Address, "Releyendo las averías");
            _after ??= new ModuleReread(Service, Source!, pending.Vin, pending.Address);
            return _after.Step() && Complete(_after);
        }

        private void Interrupted(string reason)
        {
            if (_reported)
            {
                return;
            }

            if (_sent)
            {
                Complete(_after?.Module is null ? null : _after);
            }
            else
            {
                Abort(reason);
            }
        }

        private bool Abort(string reason) => Report(OperationOutcome.Aborted, $"No se ha enviado nada: {reason}", [], null);

        private bool Complete(ModuleReread? after)
        {
            var read = after?.Module is { Status: ResultStatus.Ok, Faults: { } list } ? list : null;
            var faults = pending.Copy.Faults!
                .Zip(pending.Faults, (before, shown) => new OperationFaultResult(shown.Code, shown.CodeHex, shown.Text,
                    shown.Original, Compare(before, read)))
                .ToList();
            foreach (var added in read?.Where(r => pending.Faults.All(f => f.Code != r.Code)) ?? [])
            {
                var (text, original) = Service._views.FaultName(after!.Module!, added);
                faults.Add(new OperationFaultResult(
                    added.Code, added.Code.ToString("X4"), text, original, FaultOutcome.New));
            }

            var (outcome, message) = ClearOutcome.Describe(_write, read is not null, faults);
            return Report(outcome, message, faults, after?.ScanId);
        }

        private static FaultOutcome Compare(ScannedFault before, IReadOnlyList<ScannedFault>? read) =>
            read is null ? FaultOutcome.Unread : ClearOutcome.Compare(before, read.FirstOrDefault(r => r.Code == before.Code));

        /// <summary>
        /// Da el resultado pase lo que pase: si no se puede anotar, queda sin terminar en el registro y el próximo arranque lo
        /// dirá.
        /// </summary>
        private bool Report(
            OperationOutcome outcome, string message, IReadOnlyList<OperationFaultResult> faults, long? afterScanId)
        {
            _reported = true;
            var result = new OperationResult(outcome, message, faults, pending.CopyScanId, afterScanId);
            try
            {
                Service._operations.Finish(Id, pending.Address, result);
                if (outcome == OperationOutcome.Verified && !Service._options.Simulate)
                {
                    Service._milestones.FirstClear(new Milestone3(Service._time.GetUtcNow(), pending.Vin, pending.Address));
                }
            }
            catch (SqliteException e)
            {
                result = result with { Message = $"{message} El resultado no se ha podido guardar: {e.Message}" };
            }

            Service._log.Audit("borrado de averías", new
            {
                modulo = pending.Address.ToString("X2"),
                resultado = outcome.ToString(),
                detalle = message,
                copia = pending.CopyScanId,
                relectura = afterScanId,
                averias = faults.Select(f => $"{f.CodeHex} {f.Result}").ToList(),
            });
            Release();
            _completion.TrySetResult(result);
            return true;
        }
    }
}
