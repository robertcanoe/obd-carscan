using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Cable;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>
/// La comprobación del cable contra uno simulado al que se le estropean las respuestas a voluntad: cuenta lo que ha fallado, ni
/// más ni menos, y no le pregunta al coche más de lo necesario.
/// </summary>
public sealed class CableCheckTests
{
    private const ushort Speed = 0x000D;
    private const int Short = 40;
    private const int Long = 20;

    private static async Task<(RunningService Service, TestWindow Window)> Connected(string? profile = null)
    {
        var service = await RunningService.Start(profile: profile);
        var window = await service.OpenWindow();
        await service.Connect(window);
        var checks = service.Service<CableCheckService>();
        checks.ShortRequests = Short;
        checks.LongRequests = Long;
        checks.UnplugTakes = TimeSpan.FromMilliseconds(200);
        service.Cable.ClearRequests();
        return (service, window);
    }

    private static async Task<(JsonElement Done, JsonElement Stored)> Check(RunningService service, TestWindow window)
    {
        var response = await service.Send(HttpMethod.Post, "/api/cable-checks", window);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetString();
        var done = await window.WaitFor("cable.done", d => d.GetProperty("jobId").GetString() == job, TimeSpan.FromSeconds(60));
        var stored = (await service.Get("/api/cable-checks")).EnumerateArray().First();
        Assert.Equal(done.GetProperty("checkId").GetInt64(), stored.GetProperty("id").GetInt64());
        return (done, stored.GetProperty("result"));
    }

    private static int Sum(JsonElement result, string what) =>
        result.GetProperty("series").EnumerateArray().Sum(s => s.GetProperty(what).GetInt32());

    [Fact]
    public async Task Un_cable_bueno_contesta_a_todo_y_solo_se_leen_dos_cosas_de_la_DDE()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Cable.ResponseDelay = TimeSpan.FromMilliseconds(12);

        var (done, result) = await Check(service, window);

        Assert.Equal("good", done.GetProperty("verdict").GetString());
        Assert.Equal(Short + Long, result.GetProperty("sent").GetInt32());
        Assert.Equal(Short + Long, result.GetProperty("answered").GetInt32());
        Assert.Equal(0, result.GetProperty("failed").GetInt32());
        Assert.Contains($"{Short + Long} de {Short + Long}", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
        Assert.All(result.GetProperty("series").EnumerateArray(),
            s => Assert.InRange(s.GetProperty("timing").GetProperty("median").GetDouble(), 12, 200));
        Assert.Equal("d71n47c0", result.GetProperty("engine").GetString(), ignoreCase: true);
        Assert.InRange(result.GetProperty("voltage").GetDouble(), 11, 15);

        var asked = service.Cable.Requests;
        Assert.All(asked, r => Assert.Equal(KwpRequests.EngineAddress, r.Target));
        Assert.All(asked, r => Assert.True(r.Data is [0x1A, 0x80] or [0x2C, 0x10, ..]));
        Assert.Contains(asked, r => r.Data.Length > 20);
    }

    [Fact]
    public async Task Lo_que_llega_danado_se_cuenta_y_con_muchos_fallos_no_se_sigue_insistiendo()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Service<CableCheckService>().ShortRequests = 4000;
        var asked = 0;
        service.Cable.Behaviour = (_, request) =>
            request[0] == 0x1A && Interlocked.Increment(ref asked) % 4 == 0 ? Misbehaviour.BadChecksum : Misbehaviour.None;

        var (done, result) = await Check(service, window);

        Assert.Equal("unreliable", done.GetProperty("verdict").GetString());
        Assert.Equal(20, Sum(result, "damaged"));
        Assert.Equal(80, result.GetProperty("sent").GetInt32());
        Assert.Equal(60, result.GetProperty("answered").GetInt32());
        Assert.Contains("20 dañadas", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Una_respuesta_perdida_de_cada_cien_o_menos_no_condena_el_cable_pero_se_dice()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Service<CableCheckService>().ShortRequests = 100;
        var asked = 0;
        service.Cable.Behaviour = (_, request) =>
            request[0] == 0x1A && Interlocked.Increment(ref asked) == 50 ? Misbehaviour.Silent : Misbehaviour.None;

        var (done, result) = await Check(service, window);

        Assert.Equal("occasional", done.GetProperty("verdict").GetString());
        Assert.Equal(1, Sum(result, "silent"));
        Assert.Equal(120, result.GetProperty("sent").GetInt32());
        Assert.Contains("1 sin respuesta", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
    }

    /// <param name="lost">Uno suelto se cuenta y se sigue; dos seguidos ya no.</param>
    [Theory]
    [InlineData(1, "occasional", 120)]
    [InlineData(2, "unreliable", 51)]
    public async Task Un_eco_perdido_se_cuenta_aunque_al_repetir_la_pregunta_salga_bien(int lost, string verdict, int sent)
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Service<CableCheckService>().ShortRequests = 100;
        var asked = 0;
        service.Cable.Behaviour = (_, request) =>
        {
            if (request[0] == 0x1A && Interlocked.Increment(ref asked) == 50)
            {
                service.Cable.Losing = lost;
            }

            return Misbehaviour.None;
        };

        var (done, result) = await Check(service, window);

        Assert.Equal(verdict, done.GetProperty("verdict").GetString());
        Assert.Equal(1, Sum(result, "noEcho"));
        Assert.Equal(sent, result.GetProperty("sent").GetInt32());
        Assert.Equal(sent - 1, result.GetProperty("answered").GetInt32());
        Assert.Contains("1 sin eco", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
    }

    /// <summary>La suma de comprobación es de un byte: hay daños que no nota, y son los peligrosos.</summary>
    [Fact]
    public async Task Una_sola_respuesta_cambiada_con_la_suma_bien_basta_para_no_fiarse()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        var asked = 0;
        service.Cable.Script = (target, request) =>
        {
            if (request[0] != 0x1A || Interlocked.Increment(ref asked) != 7)
            {
                return null;
            }

            byte[] answer = [.. service.Cable.Car.Ecu(target).Respond(request)!];
            answer[^1] ^= 0x01;
            return [SimulatedFrame.From(target, 0, answer)];
        };

        var (done, result) = await Check(service, window);

        Assert.Equal("unreliable", done.GetProperty("verdict").GetString());
        Assert.Equal(1, Sum(result, "changed"));
        Assert.Equal(Short + Long - 1, result.GetProperty("answered").GetInt32());
    }

    [Fact]
    public async Task Sin_eco_se_pregunta_una_vez_y_se_dice_que_le_falta_corriente()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Cable.NoVehicleSupply = true;

        var (done, _) = await Check(service, window);

        Assert.Equal("no_echo", done.GetProperty("verdict").GetString());
        Assert.InRange(service.Cable.Requests.Count, 1, 3);

        // Con el puerto ya cerrado por eso, se abre otra vez y se llega a lo mismo; y al darle corriente, funciona.
        window.Forget();
        Assert.Equal("no_echo", (await Check(service, window)).Done.GetProperty("verdict").GetString());
        service.Cable.NoVehicleSupply = false;
        window.Forget();
        Assert.Equal("good", (await Check(service, window)).Done.GetProperty("verdict").GetString());
    }

    [Fact]
    public async Task Con_el_contacto_quitado_se_deja_de_preguntar_enseguida()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Cable.IgnitionOn = false;

        var (done, result) = await Check(service, window);

        Assert.Equal("car_silent", done.GetProperty("verdict").GetString());
        Assert.Equal(5, result.GetProperty("sent").GetInt32());
        Assert.Contains("DCAN", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Si_se_quita_el_contacto_o_el_cable_a_mitad_no_se_le_echa_la_culpa_al_cable(bool unplug)
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        var asked = 0;
        service.Cable.Behaviour = (_, _) =>
        {
            if (Interlocked.Increment(ref asked) > 25)
            {
                service.Cable.Unplugged = unplug;
                service.Cable.IgnitionOn = unplug;
            }

            return service.Cable.IgnitionOn ? Misbehaviour.None : Misbehaviour.Silent;
        };

        var (done, result) = await Check(service, window);

        Assert.Equal("interrupted", done.GetProperty("verdict").GetString());
        Assert.Contains(unplug ? "Cable desconectado." : "ha dejado de contestar", done.GetProperty("summary").GetString(),
            StringComparison.Ordinal);
        Assert.InRange(result.GetProperty("answered").GetInt32(), 24, 26);
    }

    /// <summary>
    /// El puerto falla un instante antes de desaparecer. Lo encontró el ensayo con el cable emulado: en ese hueco se decía que el
    /// cable no era de fiar.
    /// </summary>
    [Fact]
    public async Task Recien_desenchufado_tampoco_se_culpa_al_cable_aunque_el_sistema_aun_ensene_su_puerto()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Service<CableCheckService>().UnplugTakes = TimeSpan.FromSeconds(20);
        var asked = 0;
        var gone = Task.CompletedTask;
        service.Cable.Behaviour = (_, _) =>
        {
            if (Interlocked.Increment(ref asked) == 11)
            {
                service.Cable.StillListed = true;
                service.Cable.Unplugged = true;
                gone = Task.Delay(400).ContinueWith(t => service.Cable.StillListed = false, TaskScheduler.Default);
            }

            return Misbehaviour.None;
        };

        var (done, _) = await Check(service, window);

        Assert.Equal("interrupted", done.GetProperty("verdict").GetString());
        Assert.Contains("Cable desconectado.", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
        await gone;
    }

    [Fact]
    public async Task No_se_hace_en_marcha_y_si_arranca_a_mitad_se_para()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Service<CableCheckService>().LongRequests = 5000;
        var response = await service.Send(HttpMethod.Post, "/api/cable-checks", window);
        response.EnsureSuccessStatusCode();
        await window.WaitFor("cable.progress", d => d.GetProperty("done").GetInt32() > Short + 5, TimeSpan.FromSeconds(30));

        service.Cable.Car.Ecu(KwpRequests.EngineAddress).LiveRaw[Speed] = [30];

        var done = await window.WaitFor("cable.done", _ => true, TimeSpan.FromSeconds(30));
        Assert.Equal("interrupted", done.GetProperty("verdict").GetString());
        Assert.Contains("en marcha", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
        await window.WaitFor("session", s => s.GetProperty("moving").GetBoolean(), TimeSpan.FromSeconds(10));
        var refused = await service.Send(HttpMethod.Post, "/api/cable-checks", window);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("moviendo", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_se_mezcla_con_un_escaneo_y_se_puede_cancelar()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        service.Service<CableCheckService>().ShortRequests = 100_000;
        (await service.Send(HttpMethod.Post, "/api/cable-checks", window)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Conflict, (await service.Send(HttpMethod.Post, "/api/scans", window)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await service.Send(HttpMethod.Delete, "/api/cable-checks/current", window)).StatusCode);

        var done = await window.WaitFor("cable.done", _ => true, TimeSpan.FromSeconds(10));
        Assert.Equal("interrupted", done.GetProperty("verdict").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await service.Send(HttpMethod.Delete, "/api/cable-checks/current", window)).StatusCode);
        Assert.True((await service.Scan(window)).GetProperty("complete").GetBoolean());
    }

    [Fact]
    public async Task Al_cerrar_la_ultima_ventana_se_para()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        service.Service<CableCheckService>().ShortRequests = 100_000;
        (await service.Send(HttpMethod.Post, "/api/cable-checks", window)).EnsureSuccessStatusCode();
        await window.WaitFor("cable.progress", _ => true, TimeSpan.FromSeconds(10));

        await window.DisposeAsync();

        var until = DateTime.UtcNow.AddSeconds(15);
        while (service.Service<CableCheckService>().Running && DateTime.UtcNow < until)
        {
            await Task.Delay(50);
        }

        Assert.False(service.Service<CableCheckService>().Running);
        await Task.Delay(300);
        var asked = service.Cable.Requests.Count;
        await Task.Delay(1000);
        Assert.Equal(asked, service.Cable.Requests.Count);
    }

    /// <summary>La DDE solo recuerda la última lista: si la comprobación la cambia, lo que se lea después tiene que volver a definirla.</summary>
    [Fact]
    public async Task Despues_los_valores_en_vivo_siguen_siendo_los_que_son()
    {
        var (service, window) = await Connected();
        await using var _ = service;
        await using var __ = window;
        (await service.Send(HttpMethod.Put, "/api/telemetry", window, new { parameters = new[] { "INMOT", "ITMOT" } }))
            .EnsureSuccessStatusCode();
        static bool Plausible(JsonElement sample) =>
            sample.GetProperty("values") is var values
            && values.GetProperty("INMOT").GetDouble() is > 700 and < 1000
            && values.GetProperty("ITMOT").GetDouble() is > 80 and < 90;
        Assert.True(Plausible(await window.WaitFor("telemetry", _ => true, TimeSpan.FromSeconds(10))));

        await Check(service, window);

        window.Forget();
        for (var i = 0; i < 3; i++)
        {
            Assert.True(Plausible(await window.WaitFor("telemetry", _ => true, TimeSpan.FromSeconds(10))));
        }
    }

    [Fact]
    public async Task Sin_conocer_la_electronica_solo_se_prueba_con_respuestas_cortas_y_se_dice()
    {
        var (service, window) = await Connected(profile: "/no/existe/perfil.sqlite");
        await using var _ = service;
        await using var __ = window;

        var (done, result) = await Check(service, window);

        Assert.Equal("good", done.GetProperty("verdict").GetString());
        Assert.Single(result.GetProperty("series").EnumerateArray());
        Assert.Contains("Solo se ha probado con respuestas cortas", done.GetProperty("summary").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(service.Cable.Requests, r => r.Data[0] == 0x2C);
    }

    [Fact]
    public async Task Sin_cable_elegido_no_empieza()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();

        var refused = await service.Send(HttpMethod.Post, "/api/cable-checks", window);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Empty(service.Cable.Requests);
    }

    [Theory]
    [InlineData(600, 0, 0, 0, CableVerdict.Good)]
    [InlineData(600, 6, 0, 0, CableVerdict.Occasional)]
    [InlineData(600, 7, 0, 0, CableVerdict.Unreliable)]
    [InlineData(600, 0, 1, 0, CableVerdict.Unreliable)]
    [InlineData(600, 0, 0, 6, CableVerdict.Occasional)]
    [InlineData(600, 3, 0, 4, CableVerdict.Unreliable)]
    [InlineData(5, 5, 0, 0, CableVerdict.CarSilent)]
    [InlineData(1, 0, 0, 1, CableVerdict.NoEcho)]
    [InlineData(0, 0, 0, 0, CableVerdict.Interrupted)]
    public void El_veredicto_sale_de_las_cuentas(int sent, int silent, int changed, int noEcho, CableVerdict expected)
    {
        var answered = sent - silent - changed - noEcho;
        CableSeries[] series = [new("prueba", false, sent, sent, answered, 0, silent, 0, changed, noEcho, null)];

        Assert.Equal(expected, CableCheckResult.Judge(series, null));
        Assert.Equal(CableVerdict.Interrupted, CableCheckResult.Judge(series, "Se ha parado."));
        if (expected == CableVerdict.Occasional)
        {
            Assert.Equal(CableVerdict.Unreliable, CableCheckResult.Judge(series, null, cut: true));
        }
    }

    [Fact]
    public void Los_tiempos_son_los_medidos()
    {
        Assert.Null(CableTiming.From([]));
        Assert.Equal(new CableTiming(7, 7, 7, 7), CableTiming.From([7]));
        Assert.Equal(new CableTiming(1, 50, 95, 100), CableTiming.From([.. Enumerable.Range(1, 100).Select(i => (double)i).Reverse()]));
    }
}
