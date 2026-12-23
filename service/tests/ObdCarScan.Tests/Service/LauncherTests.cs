using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ObdCarScan.Service;
using ObdCarScan.Service.Launch;
using ObdCarScan.Service.Security;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Abrir y cerrar el programa de verdad: dos veces, tras un corte, con el puerto ocupado o con los datos dañados.</summary>
public sealed class LauncherTests : IDisposable
{
    private readonly string _data = Directory.CreateTempSubdirectory("obd-carscan-arranque-").FullName;

    private string Database => Path.Combine(_data, "obd-carscan.sqlite");

    private ServiceOptions Options => new() { DataDirectory = _data };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_data, recursive: true);
    }

    private static async Task<HttpStatusCode> Ask(string url)
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(url), "/api/session"));
        request.Headers.Add(LocalSecurity.KeyHeader, url[(url.IndexOf("#k=", StringComparison.Ordinal) + 3)..]);
        using var response = await http.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Al_abrirlo_otra_vez_se_vuelve_al_que_ya_esta_abierto()
    {
        using var first = RunningProgram.Start(_data, "--port", "0");
        var url = await first.Url();

        using var second = RunningProgram.Start(_data);

        Assert.Equal(0, await second.Exit());
        Assert.Contains("ya estaba abierto", second.Output, StringComparison.Ordinal);
        Assert.Equal(url, await second.Url());
        Assert.Equal(HttpStatusCode.OK, await Ask(url));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(RunningInstance.PathOf(Options)));
        }
    }

    [Fact]
    public async Task Tras_un_corte_arranca_aunque_quede_la_direccion_del_anterior()
    {
        string before;
        using (var first = RunningProgram.Start(_data, "--port", "0"))
        {
            before = await first.Url();
            first.Kill();
        }

        Assert.True(File.Exists(RunningInstance.PathOf(Options)));
        Assert.Null(await RunningInstance.Find(Options));

        using var second = RunningProgram.Start(_data, "--port", "0");
        var url = await second.Url();
        Assert.NotEqual(before, url);
        Assert.Equal(HttpStatusCode.OK, await Ask(url));
    }

    [Fact]
    public async Task Si_no_contesta_el_que_tiene_los_datos_se_dice_y_no_se_abre_nada()
    {
        new Database(Database, DataOrigin.Real, pooled: false).Initialize();
        using var held = new DataLock(Database);
        await File.WriteAllTextAsync(RunningInstance.PathOf(Options), "http://127.0.0.1:9/#k=clave");

        using var program = RunningProgram.Start(_data, "--menu");

        Assert.Equal(1, await program.Exit());
        Assert.Contains("ya está abierto con estos datos", program.Output, StringComparison.Ordinal);
    }

    /// <summary>Con el ordenador ocupado, el que está abierto puede tardar: rendirse antes sería darlo por colgado.</summary>
    [Fact]
    public async Task Si_tarda_en_contestar_se_le_espera()
    {
        using var slow = new TcpListener(IPAddress.Loopback, 0);
        slow.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)slow.LocalEndpoint).Port}/#k=clave";
        await File.WriteAllTextAsync(RunningInstance.PathOf(Options), url);
        var answering = Task.Run(async () =>
        {
            using var client = await slow.AcceptTcpClientAsync();
            await Task.Delay(5000);
            await client.GetStream().WriteAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n{}"u8.ToArray());
        });

        Assert.Equal(url, await RunningInstance.Find(Options));
        await answering;
    }

    /// <summary>El fichero solo lleva a este ordenador, y solo si quien contesta conoce la clave.</summary>
    [Theory]
    [InlineData("http://example.com/#k=clave")]
    [InlineData("https://127.0.0.1:1/#k=clave")]
    [InlineData("file:///etc/passwd#k=clave")]
    [InlineData("http://127.0.0.1:1/")]
    [InlineData("")]
    public async Task Una_direccion_que_no_es_la_propia_no_se_abre(string content)
    {
        await File.WriteAllTextAsync(RunningInstance.PathOf(Options), content);

        Assert.Null(await RunningInstance.Find(Options));
    }

    [Fact]
    public async Task Con_el_puerto_ocupado_se_usa_otro_salvo_que_se_haya_pedido_ese()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var busy = ((IPEndPoint)other.LocalEndpoint).Port;
        Assert.False(Launcher.IsFree(busy));
        using (var asked = RunningProgram.Start(_data, "--port", $"{busy}"))
        {
            Assert.Equal(1, await asked.Exit());
            Assert.Contains($"El puerto {busy} está ocupado", asked.Output, StringComparison.Ordinal);
        }

        using var usual = new TcpListener(IPAddress.Loopback, ServiceOptions.DefaultPort);
        try
        {
            usual.Start();
        }
        catch (SocketException)
        {
            // Lo usa otro programa de este ordenador: para la prueba es lo mismo.
        }

        using var program = RunningProgram.Start(_data);
        var url = await program.Url();
        Assert.NotEqual(ServiceOptions.DefaultPort, new Uri(url).Port);
        Assert.Equal(HttpStatusCode.OK, await Ask(url));
    }

    [Fact]
    public async Task Con_los_datos_danados_lo_dice_y_no_los_toca()
    {
        var damaged = new byte[8192];
        new Random(1).NextBytes(damaged);
        await File.WriteAllBytesAsync(Database, damaged);

        using var program = RunningProgram.Start(_data, "--port", "0");

        Assert.Equal(1, await program.Exit());
        Assert.Contains("están dañados", program.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", program.Output, StringComparison.Ordinal);
        Assert.Equal(damaged, await File.ReadAllBytesAsync(Database));
    }

    [Fact]
    public async Task Cerrar_la_ventana_de_la_terminal_lo_cierra_en_orden()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var program = RunningProgram.Start(_data, "--port", "0");
        await program.Url();

        using (var kill = Process.Start("kill", ["-HUP", $"{program.Id}"]))
        {
            await kill.WaitForExitAsync();
        }

        Assert.Equal(0, await program.Exit());
        Assert.False(File.Exists(RunningInstance.PathOf(Options)));
        var kinds = new Database(Database, DataOrigin.Real, pooled: false).Read(c => c.Query(
            "SELECT kind FROM audit ORDER BY id DESC LIMIT 1", r => r.GetString(0)));
        Assert.Equal(["servicio detenido"], kinds);
    }

    /// <summary>El motor usa un hilo que no es de fondo: si se quedara esperando al cable, no podría impedir que se cierre.</summary>
    [Fact]
    public async Task Se_cierra_aunque_algo_se_haya_quedado_atascado()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var program = RunningProgram.Start(_data, stuck: true, "--port", "0");
        await program.Url();

        using (var kill = Process.Start("kill", ["-TERM", $"{program.Id}"]))
        {
            await kill.WaitForExitAsync();
        }

        Assert.Equal(0, await program.Exit());
        Assert.False(File.Exists(RunningInstance.PathOf(Options)));
    }

    [Fact]
    public async Task Se_puede_cerrar_desde_la_interfaz_y_avisa_a_las_ventanas()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await using var watching = await service.OpenWindow();

        // Una ventana que solo mira no lo puede cerrar.
        Assert.False((await service.Send(HttpMethod.Post, "/api/shutdown", watching)).IsSuccessStatusCode);
        Assert.False(service.App.Lifetime.ApplicationStopping.IsCancellationRequested);

        Assert.Equal(HttpStatusCode.Accepted, (await service.Send(HttpMethod.Post, "/api/shutdown", window)).StatusCode);

        await watching.WaitFor("closing", _ => true, TimeSpan.FromSeconds(5));
        Assert.True(await Task.Run(() => service.App.Lifetime.ApplicationStopping.WaitHandle.WaitOne(TimeSpan.FromSeconds(5))));
    }
}
