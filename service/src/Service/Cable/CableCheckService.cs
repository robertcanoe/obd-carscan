using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service.Cable;

/// <summary>
/// Mide si un cable es de fiar: le hace a la electrónica del motor muchas veces las mismas dos lecturas y cuenta lo que se pierde,
/// lo que llega dañado, lo que cambia y lo que tarda. Sin repetir ninguna, para que cada fallo se vea. No dice si el chip es
/// auténtico: dice si con él se puede leer.
/// </summary>
public sealed class CableCheckService(
    DiagnosisWorker worker, DiagnosisSession session, IPortScanner ports, CableCheckStore store, ClientHub hub, LogStore log,
    TimeProvider time)
{
    private const string JobKind = "cable-check";

    private readonly Lock _gate = new();
    private CheckJob? _job;

    /// <summary>Cuántas veces se pregunta quién es: la respuesta es corta y siempre la misma.</summary>
    public int ShortRequests { get; set; } = 400;

    /// <summary>
    /// Cuántas veces se lee algo largo: esas respuestas son las que más sufren. En la serie E, muchos valores a la vez; en la F, donde
    /// se leen de uno en uno, la lista de piezas y programas; con un adaptador OBD, el nombre del programa del motor.
    /// </summary>
    public int LongRequests { get; set; } = 200;

    /// <summary>Lo más que se espera a que el sistema quite el puerto de un cable que se acaba de desenchufar.</summary>
    public TimeSpan UnplugTakes { get; set; } = TimeSpan.FromSeconds(2);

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

    /// <returns>El trabajo en marcha o uno nuevo (nunca dos a la vez).</returns>
    public string Start()
    {
        lock (_gate)
        {
            if (_job is not { Finished: false, CancelRequested: false })
            {
                _job = new CheckJob(this);
                worker.Post(_job);
            }

            return _job.Id;
        }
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

    private void Finished(string jobId, CableCheckResult result)
    {
        session.SetActivity(null);
        long? id = null;
        try
        {
            id = store.Save(result).Id;
        }
        catch (SqliteException e)
        {
            log.Audit("comprobación del cable sin guardar", new { motivo = e.Message });
        }

        log.Audit("comprobación del cable", new
        {
            trabajo = jobId,
            resultado = result.Verdict.ToString(),
            enviadas = result.Sent,
            fallidas = result.Failed,
            motivo = result.Problem,
        });
        hub.Publish("cable.done", new { jobId, checkId = id, verdict = result.Verdict, summary = result.Summary });
    }

    /// <summary>Cuenta lo que pasa con una tanda de peticiones iguales.</summary>
    /// <param name="constant">La respuesta es siempre la misma.</param>
    private sealed class Tally(string title, bool isLong, int planned, bool constant)
    {
        private readonly List<double> _durations = [];
        private readonly Dictionary<string, int> _answers = new(StringComparer.Ordinal);
        private int _rejected;
        private int _silent;
        private int _damaged;
        private int _noEcho;

        public int Sent { get; private set; }

        public int Failed => _silent + _damaged + _noEcho;

        /// <summary>Cuántas seguidas se han quedado sin respuesta, contando la última.</summary>
        public int SilentInARow { get; private set; }

        public bool Complete => Sent >= planned;

        public bool NothingYet => _durations.Count == 0 && _damaged == 0;

        /// <param name="readable">La respuesta tenía el formato y la longitud que tocaban.</param>
        public void Add(Exchange exchange, bool readable)
        {
            Sent++;
            SilentInARow = exchange is { Resent: false, Status: ExchangeStatus.NoResponse or ExchangeStatus.StillBusy }
                ? SilentInARow + 1
                : 0;
            switch (exchange.Status)
            {
                case var _ when exchange.Resent:
                    _noEcho++;
                    break;
                case ExchangeStatus.Ok when readable:
                    _durations.Add(exchange.Duration.TotalMilliseconds);
                    var answer = Convert.ToHexString(exchange.Response!);
                    _answers[answer] = _answers.GetValueOrDefault(answer) + 1;
                    break;
                case ExchangeStatus.Rejected:
                    _rejected++;
                    _durations.Add(exchange.Duration.TotalMilliseconds);
                    break;
                case ExchangeStatus.NoResponse or ExchangeStatus.StillBusy:
                    _silent++;
                    break;
                case ExchangeStatus.CableError:
                    _noEcho++;
                    break;
                default:
                    _damaged++;
                    break;
            }
        }

        public void NoEcho()
        {
            Sent++;
            _noEcho++;
        }

        public CableSeries Result()
        {
            // La buena es la más repetida; las demás son la misma respuesta estropeada.
            var changed = constant && _answers.Count > 1 ? _answers.Values.Sum() - _answers.Values.Max() : 0;
            return new CableSeries(title, isLong, planned, Sent, _durations.Count - changed, _rejected, _silent, _damaged, changed,
                _noEcho, CableTiming.From(_durations));
        }
    }

    private sealed class CheckJob(CableCheckService service) : WorkerJob(JobKind, JobPriority.Scan)
    {
        /// <summary>Con tantas seguidas sin respuesta, el contacto está quitado: insistir mantendría despierto al coche.</summary>
        private const int SilentIsEnough = 5;

        /// <summary>Con tantos fallos ya se sabe que el cable no es de fiar: seguir solo alargaría la espera.</summary>
        private const int FailuresAreEnough = 20;

        /// <summary>Cada cuánto se mira que el coche sigue parado cuando la propia prueba no lo dice.</summary>
        private static readonly TimeSpan CheckMotionEvery = TimeSpan.FromSeconds(3);

        private Tally? _short;
        private Tally? _long;
        private IDiagnosisSource? _source;
        private CableIdentity? _cable;
        private CableKind _kind;
        private List<ParameterDefinition> _parameters = [];
        private string? _engine;
        private double? _voltage;
        private bool _movedOff;
        private DateTimeOffset _checkedAt;

        public bool Finished { get; private set; }

        public override bool Step()
        {
            if (_short is null)
            {
                return Prepare();
            }

            if (service.Session.Source != _source)
            {
                return Lost();
            }

            var series = _short.Complete ? _long! : _short;
            Ask(_source!, series);
            if (service.Session.Source != _source)
            {
                return Lost();
            }

            service.Progress(Id, _short.Sent + (_long?.Sent ?? 0), service.ShortRequests + (_long is null ? 0 : service.LongRequests));
            if (_movedOff)
            {
                return Done("El coche se ha puesto en marcha: se hace con el coche parado.");
            }

            if (series.SilentInARow >= SilentIsEnough)
            {
                return Done(_short.NothingYet
                    ? null
                    : "La electrónica del motor ha dejado de contestar a mitad. ¿Se ha quitado el contacto?");
            }

            return _short.Failed + (_long?.Failed ?? 0) >= FailuresAreEnough || (_short.Complete && _long is null or { Complete: true })
                ? Done(null)
                : false;
        }

        private bool Prepare()
        {
            var session = service.Session;
            var port = session.Snapshot.Port;
            _kind = session.Model.Cable;
            _short = new Tally(_kind == CableKind.Obd ? "Qué valores tiene el motor" : "Identificación de la electrónica del motor",
                isLong: false, service.ShortRequests, constant: true);
            if (port is null)
            {
                return Done($"No hay ningún {_kind.Word()} elegido.");
            }

            _cable = CableIdentity.From(port, service.Ports.Scan().Ports.FirstOrDefault(p => p.Is(port)));
            if (session.Motion == Motion.Moving)
            {
                return Done("El coche se está moviendo: se hace con el coche parado.");
            }

            session.SetActivity(_kind == CableKind.Obd ? "Comprobando el adaptador" : "Comprobando el cable");
            if (session.Source is null)
            {
                // El puerto se cerró porque no volvía nada: se prueba otra vez ahora.
                session.Connect(port);
            }

            _source = session.Source;
            if (_source is null)
            {
                return Lost();
            }

            if (session.Snapshot.Adapter is { } adapter)
            {
                _cable = _cable with { Product = adapter.Name ?? _cable.Product, Firmware = adapter.Firmware };
            }

            if (session.Engine is { } engine)
            {
                _engine = engine.Sgbd;
                _parameters = engine.IsImmature ? [] : Parameters(session.Model, engine);
                _long = _parameters.Count == 0 ? null : _source switch
                {
                    ObdSource => new Tally("Programa del motor", isLong: true, service.LongRequests, constant: true),
                    UdsSource => new Tally(
                        "Piezas y programas de la electrónica del motor", isLong: true, service.LongRequests, constant: true),
                    _ => new Tally($"{_parameters.Count} valores a la vez", isLong: true, service.LongRequests, constant: false),
                };
            }

            return false;
        }

        /// <summary>
        /// Tantos como caben en una petición. Primero los que dicen si el coche está parado: así se sigue vigilando mientras tanto.
        /// </summary>
        private static List<ParameterDefinition> Parameters(CarModel model, VariantData engine) =>
            new[] { model.SpeedParameter, model.VoltageParameter, model.EngineSpeedParameter }
                .Select(engine.Parameter).OfType<ParameterDefinition>()
                .Concat(engine.Parameters)
                .Where(p => p.Size > 0)
                .DistinctBy(p => p.Id)
                .Take(KwpRequests.MaxLiveParameters)
                .ToList();

        private void Ask(IDiagnosisSource source, Tally series)
        {
            if (source is ObdSource obd)
            {
                CheckStopped();
                if (!_movedOff && service.Session.Source == source)
                {
                    var reply = series == _short ? obd.Ping() : obd.ReadCalibration();
                    series.Add(reply.Exchange!, reply.IsOk);
                }

                return;
            }

            if (series == _short)
            {
                var identity = source.Identify(service.Session.Model.EngineAddress, once: true);
                series.Add(identity.Exchange!, identity.IsOk);
                return;
            }

            if (source is UdsSource uds)
            {
                CheckStopped();
                if (!_movedOff && service.Session.Source == source)
                {
                    var assembly = uds.ReadAssembly();
                    series.Add(assembly.Exchange!, assembly.IsOk);
                }

                return;
            }

            // Siempre definiendo la lista: es la petición más larga que envía la aplicación.
            var values = source.ReadEngineValues(_parameters, define: true, once: true);
            series.Add(values.Exchange!, values.IsOk);
            if (values.IsOk)
            {
                service.Session.Apply(values.Value!);
                _voltage = service.Session.Snapshot.Voltage;
                _movedOff = service.Session.Motion == Motion.Moving;
            }
        }

        /// <summary>Esas respuestas no dicen la velocidad: se lee aparte cada poco, y sin contarla en la prueba.</summary>
        private void CheckStopped()
        {
            var now = service.Now;
            if (now - _checkedAt < CheckMotionEvery && now >= _checkedAt)
            {
                return;
            }

            _checkedAt = now;
            service.Session.ReadEssentials(once: true);
            _voltage = service.Session.Snapshot.Voltage;
            _movedOff = service.Session.Motion == Motion.Moving;
        }

        /// <summary>El puerto se ha cerrado: porque no volvió el eco, porque ya no está o porque no se deja abrir.</summary>
        private bool Lost()
        {
            // Desenchufado, el puerto falla un instante antes de desaparecer: sin esperar, se culparía al cable.
            service.Session.WaitForUnplug(service.UnplugTakes);
            var snapshot = service.Session.Snapshot;
            if (snapshot.State != ConnectionState.CableReady)
            {
                return Done(snapshot.Problem ?? "Se ha cerrado la conexión.");
            }

            // El cable sigue en el USB: lo que falta es el eco. Si pasó al abrir el puerto, esa petición no está contada.
            if (_short!.Sent == 0)
            {
                _short.NoEcho();
            }

            return Done(null, cut: true);
        }

        public override void Cancelled() => Done("La has cancelado.");

        public override void Failed(Exception error) => Done(error.Message);

        private bool Done(string? problem, bool cut = false)
        {
            if (Finished)
            {
                return true;
            }

            Finished = true;
            List<CableSeries> series = [.. new[] { _short, _long }.OfType<Tally>().Where(t => t.Sent > 0).Select(t => t.Result())];
            service.Finished(Id, new CableCheckResult(_cable ?? CableIdentity.From("", null), CableCheckResult.Judge(series, problem, cut),
                series, _engine, _voltage ?? service.Session.Snapshot.Voltage, problem, _kind));
            return true;
        }
    }

    private DiagnosisSession Session => session;

    private DateTimeOffset Now => time.GetUtcNow();

    private IPortScanner Ports => ports;

    private void Progress(string jobId, int done, int total) => hub.Publish("cable.progress", new { jobId, done, total });
}
