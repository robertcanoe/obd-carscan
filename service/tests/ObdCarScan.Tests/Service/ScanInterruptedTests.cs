using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Tirar del cable a mitad de un escaneo, en cada fase: se dice qué ha pasado y lo leído no se pierde.</summary>
public sealed class ScanInterruptedTests
{
    /// <param name="after">Cuántas peticiones del escaneo llegan al coche antes de que el cable desaparezca.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(20)]
    [InlineData(45)]
    public async Task Se_guarda_como_incompleto_y_dice_que_ha_sido_el_cable(int after)
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await window.WaitFor("session", s => s.GetProperty("voltage").ValueKind == JsonValueKind.Number, TimeSpan.FromSeconds(10));
        var seen = 0;
        service.Cable.Behaviour = (_, request) =>
        {
            // El sondeo de la velocidad no cuenta: no es del escaneo.
            if (request[0] != 0x2C && Interlocked.Increment(ref seen) > after)
            {
                service.Cable.Unplugged = true;
            }

            return Misbehaviour.None;
        };

        var done = await service.Scan(window);

        Assert.False(done.GetProperty("complete").GetBoolean());
        var problem = done.GetProperty("problem").GetString()!;
        Assert.StartsWith("Cable desconectado.", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("interno", problem, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("IFH", problem, StringComparison.Ordinal);
        if (done.GetProperty("scanId").ValueKind == JsonValueKind.Number)
        {
            Assert.Contains("está guardado", problem, StringComparison.Ordinal);
            var scan = await service.Get($"/api/scans/{done.GetProperty("scanId").GetInt64()}");
            Assert.False(scan.GetProperty("complete").GetBoolean());
            Assert.Equal("Cable desconectado.", scan.GetProperty("problem").GetString());
            // Lo que no se llegó a leer no parece que esté bien.
            var last = scan.GetProperty("modules").EnumerateArray().Last();
            Assert.True(last.GetProperty("faults").ValueKind == JsonValueKind.Null
                || last.GetProperty("faultsStatus").GetString() == "ok");
        }
        else
        {
            // La búsqueda general cuenta una vez por cada una de las 16 centralitas: hasta después no hay nada leído.
            Assert.True(after < 20, "Con módulos ya leídos, el escaneo se tiene que guardar.");
        }

        service.Cable.Behaviour = null;
        service.Cable.Unplugged = false;
        await service.WaitForState("connected", TimeSpan.FromSeconds(10));
        window.Forget();
        Assert.True((await service.Scan(window)).GetProperty("complete").GetBoolean());
    }
}
