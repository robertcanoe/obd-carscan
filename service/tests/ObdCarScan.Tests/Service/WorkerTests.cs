using Microsoft.Extensions.Logging.Abstractions;
using ObdCarScan.Service.Worker;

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

        Assert.Equal(7, await worker.Run("después", JobPriority.Read, () => 7).WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(worker.Any(j => j == job));
    }
}
