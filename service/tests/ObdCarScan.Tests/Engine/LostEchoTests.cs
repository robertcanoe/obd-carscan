using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Engine;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Engine;

/// <summary>
/// Un chip que se come un byte: el telegrama no llega entero a nadie y tampoco vuelve su eco. Uno suelto no puede cortar un escaneo,
/// pero tampoco se puede esconder: es lo que delata a un cable malo.
/// </summary>
public sealed class LostEchoTests
{
    private readonly SimulatedCable _cable = new(DemoProfile.CreateCar());

    /// <param name="attended">Pedida por el usuario; si no, por la aplicación, que no insiste si el coche calla.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Una_lectura_se_repite_una_vez_y_se_dice(bool attended)
    {
        using var bus = EdiabasBus.OpenVirtual(_cable);
        var options = attended ? ExchangeOptions.Read : ExchangeOptions.Unattended;
        _cable.Losing = 1;

        var exchange = bus.Send(0x12, KwpRequests.Identification, options);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.True(exchange.Resent);
        Assert.Single(_cable.Requests);
        Assert.False(bus.Send(0x12, KwpRequests.Identification, options).Resent);
    }

    [Fact]
    public void Dos_seguidos_si_son_un_cable_que_no_funciona()
    {
        using var bus = EdiabasBus.OpenVirtual(_cable);
        _cable.Losing = 2;

        var exchange = bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Read);

        Assert.Equal(ExchangeStatus.CableError, exchange.Status);
        Assert.Empty(_cable.Requests);
        Assert.Equal(0, _cable.Losing);
    }

    /// <summary>Que no vuelva el eco no demuestra que no llegara: repetir una escritura podría hacerla dos veces.</summary>
    [Fact]
    public void Una_escritura_no_se_repite_nunca()
    {
        using var bus = EdiabasBus.OpenVirtual(_cable, OpenWrites.Lock);
        _cable.Losing = 1;

        var exchange = bus.Send(0x72, KwpRequests.ClearFaults, ExchangeOptions.Write);

        Assert.Equal(ExchangeStatus.CableError, exchange.Status);
        Assert.False(exchange.Resent);
        Assert.Empty(_cable.Requests);
    }

    [Fact]
    public void La_busqueda_general_se_repite_solo_si_no_la_ha_oido_nadie()
    {
        using var bus = EdiabasBus.OpenVirtual(_cable);
        _cable.Losing = 1;

        var replies = bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional);

        Assert.Equal(16, replies.Count);
        Assert.All(replies, r => Assert.True(r is { IsOk: true, Resent: true }));
        Assert.Single(_cable.Requests);

        _cable.Losing = 2;
        var lost = Assert.Single(bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional));
        Assert.Equal(ExchangeStatus.CableError, lost.Status);
        Assert.Single(_cable.Requests);
    }

    [Fact]
    public async Task Un_escaneo_con_ecos_perdidos_termina_entero_y_el_informe_los_cuenta()
    {
        await using var service = await RunningService.Start(_cable);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        window.Forget();
        var seen = 0;
        var lost = 0;
        _cable.Behaviour = (_, _) =>
        {
            // Cada diez peticiones, la siguiente se pierde.
            if (Interlocked.Increment(ref seen) % 10 == 0)
            {
                _cable.Losing = 1;
                lost++;
            }

            return Misbehaviour.None;
        };

        var done = await service.Scan(window);

        Assert.True(done.GetProperty("complete").GetBoolean());
        Assert.Equal("connected", (await service.Session()).GetProperty("state").GetString());
        var scan = (await service.Get("/api/scans")).EnumerateArray().First();
        Assert.Equal(16, scan.GetProperty("modules").GetInt32());
        Assert.Equal(0, scan.GetProperty("modulesWithoutAnswer").GetInt32());

        _cable.Behaviour = null;
        var noted = service.Service<LogStore>().RequestCounts().Sum(r => r.Resent);
        // La última puede haber quedado para después; la búsqueda general se anota una vez por centralita.
        Assert.InRange(noted, lost - 1, lost + 16);
        Assert.True(lost >= 5, $"{lost}");
        var export = await service.Get("/api/audit/export");
        Assert.Contains(export.GetProperty("telegrams").EnumerateArray(),
            t => t.GetProperty("resent").GetBoolean() && t.GetProperty("status").GetString() == "Ok");
        Assert.Contains("<th>Repetidas</th>", await service.Http.GetStringAsync("/api/connection/report"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Las_consultas_automaticas_no_cortan_la_conexion_y_quedan_anotadas_solo_si_se_repiten()
    {
        await using var service = await RunningService.Start(_cable);
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        await window.WaitFor("session", s => s.GetProperty("voltage").ValueKind == JsonValueKind.Number, TimeSpan.FromSeconds(10));
        var log = service.Service<LogStore>();
        var before = log.Telegrams(1000).Count;
        window.Forget();

        _cable.Losing = 1;
        var until = DateTime.UtcNow.AddSeconds(15);
        while (!log.Telegrams(1000).Any(t => t.Resent) && DateTime.UtcNow < until)
        {
            Assert.Equal("connected", (await service.Session()).GetProperty("state").GetString());
            await Task.Delay(50);
        }

        var noted = log.Telegrams(1000);
        Assert.Equal(before + 1, noted.Count);
        Assert.True(noted[0] is { Resent: true, Status: "Ok" });
    }
}
