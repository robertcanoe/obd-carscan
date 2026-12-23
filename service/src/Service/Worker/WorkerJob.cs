namespace ObdCarScan.Service.Worker;

/// <summary>Orden de la sección 6.3: detener, escritura, lectura pedida, escaneo, telemetría.</summary>
public enum JobPriority
{
    Stop = 0,
    Write = 1,
    Read = 2,
    Scan = 3,
    Telemetry = 4,
}

/// <summary>Un trabajo del hilo de diagnosis. Cada paso hace como mucho una petición.</summary>
public abstract class WorkerJob(string kind, JobPriority priority)
{
    private volatile bool _cancelRequested;

    public string Id { get; } = Guid.NewGuid().ToString("N")[..12];

    public string Kind { get; } = kind;

    public JobPriority Priority { get; } = priority;

    /// <summary>No antes de este momento (para limitar la frecuencia de la telemetría).</summary>
    public DateTimeOffset NotBefore { get; protected set; }

    /// <summary>El reloj se ha atrasado: lo que se esperaba ya no se puede medir con él.</summary>
    internal void StopWaiting(DateTimeOffset now) => NotBefore = NotBefore > now ? now : NotBefore;

    public bool CancelRequested => _cancelRequested;

    public void RequestCancel() => _cancelRequested = true;

    /// <summary>Devuelve true cuando ha terminado.</summary>
    public abstract bool Step();

    public virtual void Cancelled()
    {
    }

    public virtual void Failed(Exception error)
    {
    }
}

/// <summary>Un trabajo de un solo paso con resultado.</summary>
public sealed class ActionJob<T>(string kind, JobPriority priority, Func<T> work) : WorkerJob(kind, priority)
{
    private readonly TaskCompletionSource<T> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<T> Completion => _completion.Task;

    public override bool Step()
    {
        _completion.TrySetResult(work());
        return true;
    }

    public override void Cancelled() => _completion.TrySetCanceled();

    public override void Failed(Exception error) => _completion.TrySetException(error);
}
