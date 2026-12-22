namespace ObdCarScan.Service.Worker;

/// <summary>
/// El único hilo que toca el cable. Ejecuta los trabajos paso a paso: antes de cada paso elige el de
/// más prioridad, así una escritura o una parada no esperan a que acabe un escaneo.
/// </summary>
public sealed partial class DiagnosisWorker : IDisposable
{
    private static readonly TimeSpan IdleWait = TimeSpan.FromMilliseconds(100);

    private readonly List<WorkerJob> _jobs = [];
    private readonly Lock _gate = new();
    private readonly AutoResetEvent _signal = new(false);
    private readonly Thread _thread;
    private readonly ILogger<DiagnosisWorker> _logger;
    private readonly TimeProvider _time;
    private volatile bool _stopping;
    private DateTimeOffset _lastTurn;

    public DiagnosisWorker(ILogger<DiagnosisWorker> logger, TimeProvider time)
    {
        _logger = logger;
        _time = time;
        // En segundo plano: una espera del motor no puede impedir que el proceso termine.
        _thread = new Thread(Loop) { IsBackground = true, Name = "diagnosis" };
    }

    /// <summary>Mantenimiento de la sesión, en este hilo y antes de cada paso.</summary>
    public Action? Upkeep { get; set; }

    /// <summary>Al terminar, en este hilo: cierra lo que solo él usa (el cable).</summary>
    public Action? Closing { get; set; }

    /// <summary>Si otro hilo no debe tocar el cable porque este todavía puede estar usándolo.</summary>
    public bool UsedElsewhere => _thread.IsAlive && Thread.CurrentThread != _thread;

    /// <summary>El trabajo cuyo paso se está ejecutando (solo tiene sentido en este hilo).</summary>
    public WorkerJob? Current { get; private set; }

    public void Start() => _thread.Start();

    public void Post(WorkerJob job)
    {
        lock (_gate)
        {
            if (_stopping)
            {
                job.RequestCancel();
                job.Cancelled();
                return;
            }

            _jobs.Add(job);
        }

        _signal.Set();
    }

    public Task<T> Run<T>(string kind, JobPriority priority, Func<T> work)
    {
        var job = new ActionJob<T>(kind, priority, work);
        Post(job);
        return job.Completion;
    }

    public void Cancel(Func<WorkerJob, bool> which)
    {
        lock (_gate)
        {
            foreach (var job in _jobs.Where(which))
            {
                job.RequestCancel();
            }
        }

        _signal.Set();
    }

    public bool Any(Func<WorkerJob, bool> which)
    {
        lock (_gate)
        {
            return _jobs.Any(which);
        }
    }

    /// <summary>Si hay algo pendiente que no sea telemetría.</summary>
    public bool IsBusy => Any(j => j.Priority < JobPriority.Telemetry);

    private void Loop()
    {
        while (!_stopping)
        {
            try
            {
                Upkeep?.Invoke();
            }
            catch (Exception e)
            {
                LogUpkeepFailed(_logger, e);
            }

            var (job, wait) = Next();
            if (job is null)
            {
                _signal.WaitOne(wait);
                continue;
            }

            var done = true;
            try
            {
                if (job.CancelRequested)
                {
                    job.Cancelled();
                }
                else
                {
                    Current = job;
                    done = job.Step();
                }
            }
            catch (Exception e)
            {
                LogJobFailed(_logger, job.Kind, e);
                Fail(job, e);
            }
            finally
            {
                Current = null;
            }

            if (done)
            {
                lock (_gate)
                {
                    _jobs.Remove(job);
                }
            }
        }

        foreach (var job in Pending())
        {
            job.RequestCancel();
            try
            {
                job.Cancelled();
            }
            catch (Exception e)
            {
                LogJobFailed(_logger, job.Kind, e);
            }
        }

        try
        {
            Closing?.Invoke();
        }
        catch (Exception e)
        {
            LogUpkeepFailed(_logger, e);
        }
    }

    /// <summary>
    /// Avisa al trabajo de que ha fallado. Si eso también falla no se lleva por delante este hilo, y con él el servicio.
    /// </summary>
    private void Fail(WorkerJob job, Exception error)
    {
        try
        {
            job.Failed(error);
        }
        catch (Exception e)
        {
            LogJobFailed(_logger, job.Kind, e);
        }
    }

    private List<WorkerJob> Pending()
    {
        lock (_gate)
        {
            var pending = _jobs.ToList();
            _jobs.Clear();
            return pending;
        }
    }

    private (WorkerJob? Job, TimeSpan Wait) Next()
    {
        lock (_gate)
        {
            if (_jobs.Count == 0)
            {
                return (null, IdleWait);
            }

            var now = _time.GetUtcNow();
            if (now < _lastTurn)
            {
                foreach (var waiting in _jobs)
                {
                    waiting.StopWaiting(now);
                }
            }

            _lastTurn = now;
            // OrderBy es estable: dentro de la misma prioridad se respeta el orden de llegada.
            var job = _jobs.FirstOrDefault(j => j.CancelRequested)
                ?? _jobs.Where(j => j.NotBefore <= now).OrderBy(j => j.Priority).FirstOrDefault();
            if (job is not null)
            {
                return (job, TimeSpan.Zero);
            }

            var wait = _jobs.Min(j => j.NotBefore) - now;
            return (null, wait < TimeSpan.FromMilliseconds(1) ? TimeSpan.FromMilliseconds(1) : wait < IdleWait ? wait : IdleWait);
        }
    }

    /// <summary>Cancela lo pendiente y espera a que termine la petición en curso.</summary>
    public void Stop(TimeSpan timeout)
    {
        lock (_gate)
        {
            _stopping = true;
        }

        _signal.Set();
        if (_thread.IsAlive && !_thread.Join(timeout))
        {
            LogStillBusy(_logger);
        }
    }

    public void Dispose()
    {
        Stop(TimeSpan.FromSeconds(1));
        if (_thread.IsAlive)
        {
            return; // Sigue esperando al motor: no se libera lo que todavía puede usar.
        }

        _signal.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Fallo en el mantenimiento de la sesión")]
    private static partial void LogUpkeepFailed(ILogger logger, Exception e);

    [LoggerMessage(Level = LogLevel.Error, Message = "Fallo en el trabajo {Kind}")]
    private static partial void LogJobFailed(ILogger logger, string kind, Exception e);

    [LoggerMessage(Level = LogLevel.Warning, Message = "El hilo de diagnosis sigue esperando al motor; el proceso termina igualmente.")]
    private static partial void LogStillBusy(ILogger logger);
}
