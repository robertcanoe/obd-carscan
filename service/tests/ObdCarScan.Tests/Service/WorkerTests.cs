using Microsoft.Extensions.Logging.Abstractions;
using ObdCarScan.Service.Worker;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

public sealed class WorkerTests
{
    private sealed class Hopeless() : WorkerJob("sin remedio", JobPriority.Scan)
    {
        public override bool Step() => throw new InvalidOperationException("falla el paso");

        public override void Failed(Exception error) => throw new InvalidOperationException("y falla al decirlo");

        public override void Cancelled() => throw new InvalidOperationException("y al cancelar");
    }

    /// <summary>
    /// Regresión: si un trabajo fallaba y también fallaba al avisar (por ejemplo, sin poder escribir en la base de datos), la
    /// excepción cerraba el programa entero.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Un_trabajo_que_falla_dos_veces_no_se_lleva_el_servicio_por_delante(bool cancelled)
    {
        using var worker = new DiagnosisWorker(NullLogger<DiagnosisWorker>.Instance, TimeProvider.System);
        var job = new Hopeless();
        worker.Post(job);
        if (cancelled)
        {
            worker.Cancel(j => j == job);
        }

        worker.Start();

        // Con menos prioridad que el que falla: así no puede adelantarse y va siempre después.
        Assert.Equal(7, await worker.Run("después", JobPriority.Telemetry, () => 7).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(worker.Any(j => j == job));
    }

    private sealed class Waiting(TimeProvider time) : WorkerJob("esperando", JobPriority.Telemetry)
    {
        private int _steps;

        public TaskCompletionSource Second { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource First { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override bool Step()
        {
            if (++_steps == 1)
            {
                NotBefore = time.GetUtcNow() + TimeSpan.FromMinutes(5);
                First.TrySetResult();
                return false;
            }

            Second.TrySetResult();
            return true;
        }
    }

    /// <summary>Regresión: un trabajo que esperaba cinco minutos esperaba una hora más si el reloj se atrasaba una hora.</summary>
    [Fact]
    public async Task Un_reloj_que_se_atrasa_no_deja_un_trabajo_esperando()
    {
        var time = new ShiftedTime();
        using var worker = new DiagnosisWorker(NullLogger<DiagnosisWorker>.Instance, time);
        var job = new Waiting(time);
        worker.Post(job);
        worker.Start();
        await job.First.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(300);
        Assert.False(job.Second.Task.IsCompleted);

        time.Shift(TimeSpan.FromHours(-1));

        await job.Second.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
