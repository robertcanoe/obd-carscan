using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.FileProviders;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Api;
using ObdCarScan.Service.Backup;
using ObdCarScan.Service.Cable;
using ObdCarScan.Service.Connection;
using ObdCarScan.Service.Faults;
using ObdCarScan.Service.Live;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Maintenance;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Profiles;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Scans;
using ObdCarScan.Service.Security;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Settings;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Telemetry;
using ObdCarScan.Service.Vehicle;
using ObdCarScan.Service.Worker;

namespace ObdCarScan.Service;

/// <summary>Monta el servicio. Las pruebas lo arrancan igual que el programa, con un cable simulado.</summary>
public static class ServiceHost
{
    /// <param name="cable">Con qué cable se trabaja; por defecto, el serie o el simulador según las opciones.</param>
    /// <param name="documentGeneration">
    /// Al generar OpenAPI al compilar no se toca el disco ni el cable.
    /// </param>
    /// <param name="writes">
    /// El cierre de las escrituras. El programa no lo indica y vale <see cref="WriteLock.Closed"/>, el único que existe fuera de
    /// las pruebas.
    /// </param>
    public static WebApplication Create(
        ServiceOptions options, Func<IServiceProvider, ICableFactory>? cable = null, string[]? args = null,
        bool documentGeneration = false,
        OperationPolicy? policy = null, TimeProvider? time = null, WriteLock? writes = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = args ?? [] });
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        // Si no arranca lo cuenta Program, en una línea y no en una traza.
        builder.Logging.AddFilter("Microsoft.Extensions.Hosting.Internal.Host", LogLevel.None);
        // Solo en el propio equipo (127.0.0.1); las variables de entorno de URL no lo cambian.
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, options.Port));
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(2));
        builder.Services.ConfigureHttpJsonOptions(o => ApiJson.Configure(o.SerializerOptions));
        builder.Services.AddOpenApi();
        // La interfaz viaja comprimida (T-703). Las respuestas de la API, no: son pequeñas y llevan datos del coche.
        builder.Services.AddResponseCompression(o => o.MimeTypes =
            ["text/html", "text/css", "text/javascript", "application/javascript", "image/svg+xml"]);

        var services = builder.Services;
        services.AddSingleton(options);
        services.AddSingleton(time ?? TimeProvider.System);
        services.AddSingleton(new SessionKey(options.FixedKey));
        services.AddSingleton(new Database(options.Database, options.Origin));
        services.AddSingleton(_ => new DataLock(options.Database));
        services.AddSingleton<LogStore>();
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<CarSelection>();
        services.AddSingleton<ScanStore>();
        services.AddSingleton<CarChecks>();
        services.AddSingleton<Milestones>();
        services.AddSingleton<OperationLog>();
        services.AddSingleton<MilestoneViews>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<DiagnosisViews>();
        services.AddSingleton<ProfileManager>();
        services.AddSingleton(writes ?? WriteLock.Closed);
        services.AddSingleton(cable ?? CreateCableFactory);
        // Solo con el cable simulado (nunca toca un coche) se puede escribir con tablas sin revisar.
        services.AddSingleton(sp => policy ?? OperationPolicy.Default(
            simulatedCable: options.Simulate && sp.GetRequiredService<ICableFactory>() is SimulatorCableFactory));
        services.AddSingleton<IPortScanner>(_ => OperatingSystem.IsWindows() ? new WindowsPortScanner() : new LinuxPortScanner());
        services.AddSingleton<DiagnosisWorker>();
        services.AddSingleton<DiagnosisSession>();
        services.AddSingleton<ClientHub>();
        services.AddSingleton<ScanService>();
        services.AddSingleton<CableCheckStore>();
        services.AddSingleton<CableCheckService>();
        services.AddSingleton<OperationService>();
        services.AddSingleton<TelemetryService>();
        services.AddSingleton<CatalogService>();
        services.AddSingleton<ConnectionEvidence>();
        services.AddSingleton<VehicleViews>();
        services.AddSingleton<MaintenanceStore>();
        services.AddSingleton<PanelStore>();
        services.AddSingleton<ThresholdStore>();
        services.AddSingleton<RecordingStore>();
        services.AddSingleton<RecordingService>();
        services.AddSingleton<ThresholdMonitor>();
        services.AddSingleton<AppState>();

        var app = builder.Build();
        // Primero: la comprobación de seguridad necesita saber si la petición es un WebSocket.
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });
        app.UseLocalSecurity(app.Services.GetRequiredService<SessionKey>(), options);
        app.UseResponseCompression();
        app.MapApi();
        MapSocket(app);
        MapInterface(app);
        if (!documentGeneration)
        {
            try
            {
                Wire(app, options);
            }
            catch
            {
                // Suelta la base de datos y el bloqueo de la carpeta.
                ((IDisposable)app).Dispose();
                throw;
            }
        }

        return app;
    }

    /// <summary>La dirección con la que abrir la interfaz: la clave va en el fragmento, que no se envía.</summary>
    public static string InterfaceUrl(WebApplication app) =>
        $"{app.Urls.First().TrimEnd('/')}/#k={app.Services.GetRequiredService<SessionKey>().Value}";

    private static ICableFactory CreateCableFactory(IServiceProvider services)
    {
        if (!services.GetRequiredService<ServiceOptions>().Simulate)
        {
            return new SerialCableFactory(services.GetRequiredService<IPortScanner>(), services.GetRequiredService<SettingsStore>());
        }

        // Hay un coche simulado de cada modelo. El cable K+DCAN está en el BMW que se elija, y el adaptador, siempre en el Škoda.
        var profile = services.GetRequiredService<ProfileManager>();
        var cars = services.GetRequiredService<CarSelection>();
        var simulated = CarModel.All.ToDictionary(m => m, m => SimulatedCar.CreateDemo(m, sgbd => profile.Store?.Variant(sgbd)));
        var cable = new SimulatedCable(simulated[cars.Current.Cable == CableKind.KDcan ? cars.Current : CarModel.E90]);
        cars.Changed += (model, _) =>
        {
            if (model.Cable == CableKind.KDcan)
            {
                cable.Car = simulated[model];
            }
        };
        return new SimulatorCableFactory(cable, adapter: new SimulatedAdapter(simulated[CarModel.Rapid]));
    }

    /// <summary>Base de datos, perfil, avisos entre piezas, y arranque y parada ordenados.</summary>
    private static void Wire(WebApplication app, ServiceOptions options)
    {
        var services = app.Services;
        PrivateFiles.CreateFolder(options.DataDirectory);
        services.GetRequiredService<DataLock>();
        services.GetRequiredService<Database>().Initialize();
        var profile = services.GetRequiredService<ProfileManager>();
        var session = services.GetRequiredService<DiagnosisSession>();
        var worker = services.GetRequiredService<DiagnosisWorker>();
        var hub = services.GetRequiredService<ClientHub>();
        var scans = services.GetRequiredService<ScanService>();
        var checks = services.GetRequiredService<CableCheckService>();
        var telemetry = services.GetRequiredService<TelemetryService>();
        var log = services.GetRequiredService<LogStore>();

        var recordings = services.GetRequiredService<RecordingService>();
        if (services.GetRequiredService<RecordingStore>().CloseDangling() is > 0 and var closed)
        {
            log.Audit("grabaciones interrumpidas cerradas", new { cuantas = closed });
        }

        telemetry.AddSink(recordings);
        var thresholds = services.GetRequiredService<ThresholdMonitor>();
        telemetry.AddSink(thresholds);
        services.GetRequiredService<CarSelection>().Changed += (model, recognized) =>
        {
            // Lo que se estuviera grabando era del otro coche.
            recordings.Stop("Se ha conectado otro coche.");
            thresholds.Reload();
            hub.Publish("car", new { car = CarView.From(model), recognized });
        };
        profile.Load();
        session.HasClients = () => hub.HasClients || recordings.KeepsReading;
        session.Changed += snapshot => hub.Publish("session", snapshot);
        var hadProfile = profile.Store is not null;
        profile.Changed += status =>
        {
            hub.Publish("profile", status);
            // Con un perfil nuevo se reconocen las variantes de lo ya identificado, sin preguntar nada al coche.
            if (status.Available && !hadProfile)
            {
                _ = worker.Run("reidentify", JobPriority.Read, () =>
                {
                    session.Reidentify();
                    return true;
                });
            }

            hadProfile = status.Available;
        };
        hub.LastClientLeft += () =>
        {
            scans.Cancel();
            checks.Cancel();
            telemetry.ClientsGone();
        };

        var lifetime = app.Lifetime;
        services.GetRequiredService<OperationService>().CloseInterrupted();
        lifetime.ApplicationStarted.Register(() =>
        {
            worker.Start();
            log.Audit("servicio iniciado", new { version = AppInfo.Version, simulador = options.Simulate });
            if (options.Simulate)
            {
                _ = worker.Run("connect", JobPriority.Read, () =>
                {
                    session.Connect(services.GetRequiredService<ICableFactory>().Choose(session.Model, null, null));
                    return true;
                });
            }
        });
        lifetime.ApplicationStopping.Register(() =>
        {
            hub.Dispose();
            worker.Stop(TimeSpan.FromSeconds(3));
            recordings.Stop("El programa se ha cerrado.");
            session.Dispose();
            log.Audit("servicio detenido", new { });
        });
    }

    private static void MapSocket(WebApplication app) =>
        app.Map("/ws", async (HttpContext context, ClientHub hub, AppState state, IHostApplicationLifetime lifetime) =>
        {
            if (!context.WebSockets.IsWebSocketRequest)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync(LocalSecurity.Protocol);
            using var stopping = CancellationTokenSource.CreateLinkedTokenSource(
                context.RequestAborted, lifetime.ApplicationStopping);
            await hub.Serve(socket, (clientId, controller) => new { clientId, controller, state = state.Current() },
                stopping.Token);
        }).ExcludeFromDescription();

    /// <summary>La interfaz compilada, desde <c>wwwroot</c> junto al programa.</summary>
    private static void MapInterface(WebApplication app)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!Directory.Exists(root))
        {
            app.MapGet("/", () => Results.Text(
                    "La interfaz no está compilada. Ejecuta «pnpm build» en frontend/ y vuelve a compilar el servicio.",
                    "text/plain; charset=utf-8"))
                .ExcludeFromDescription();
            return;
        }

        var files = new PhysicalFileProvider(root);
        app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
        app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
    }

    /// <summary>Abre el navegador; si no se puede, la dirección ya está impresa.</summary>
    public static void OpenBrowser(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException
                                  or PlatformNotSupportedException or FileNotFoundException)
        {
            Console.WriteLine($"No se pudo abrir el navegador ({e.Message}). Abre la dirección a mano.");
        }
    }
}
