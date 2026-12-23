using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Launch;

/// <summary>
/// Arranca el programa. Si ya está abierto, vuelve a él; si no puede arrancar, lo dice en una frase y, abierto desde el menú, deja
/// leerla antes de que se cierre la ventana.
/// </summary>
internal static class Launcher
{
    public static async Task<int> Run(ServiceOptions options)
    {
        if (!options.PortChosen && !IsFree(options.Port))
        {
            // Nadie ha pedido ese puerto: si lo usa otro programa, vale cualquiera.
            options = options with { Port = 0 };
        }

        WebApplication app;
        try
        {
            app = ServiceHost.Create(options);
        }
        catch (DataInUseException e)
        {
            return await RunningInstance.Find(options) is { } url ? GoTo(url, options) : Fail(options, e.Message);
        }
        catch (Exception e) when (Explain(e, options) is { } reason)
        {
            return Fail(options, reason);
        }

        app.Lifetime.ApplicationStarted.Register(() => Welcome(app, options));
        app.Lifetime.ApplicationStopped.Register(() => RunningInstance.Forget(options));
        // Cerrar la ventana de la terminal también es salir: se guarda lo que hubiera en marcha.
        using var hangUp = OperatingSystem.IsWindows() ? null : PosixSignalRegistration.Create(PosixSignal.SIGHUP, context =>
        {
            context.Cancel = true;
            app.Lifetime.StopApplication();
        });
        try
        {
            await app.RunAsync();
        }
        catch (IOException e) when (e.Message.Contains("address", StringComparison.OrdinalIgnoreCase))
        {
            return Fail(options, $"El puerto {options.Port} está ocupado. Usa --port para elegir otro.");
        }

        return 0;
    }

    private static void Welcome(WebApplication app, ServiceOptions options)
    {
        var url = ServiceHost.InterfaceUrl(app);
        RunningInstance.Announce(options, url);
        Console.WriteLine();
        Console.WriteLine($"OBD CarScan {AppInfo.Version}{(options.Simulate ? " · SIMULADOR (datos inventados)" : "")}");
        Console.WriteLine($"Abre en el navegador: {url}");
        Console.WriteLine("Para salir, pulsa Ctrl+C o ciérralo en Ajustes.");
        if (options.OpenBrowser)
        {
            ServiceHost.OpenBrowser(url);
        }
    }

    private static int GoTo(string url, ServiceOptions options)
    {
        Console.WriteLine($"OBD CarScan ya estaba abierto: {url}");
        if (options.OpenBrowser)
        {
            ServiceHost.OpenBrowser(url);
        }

        return 0;
    }

    private static int Fail(ServiceOptions options, string reason)
    {
        Console.Error.WriteLine(reason);
        if (options.FromMenu && !Console.IsInputRedirected)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine("Pulsa Intro para cerrar esta ventana.");
            Console.ReadLine();
        }

        return 1;
    }

    /// <returns>Null si no se sabe explicar: entonces interesa la traza completa.</returns>
    private static string? Explain(Exception error, ServiceOptions options) => error switch
    {
        WrongDatabaseException => error.Message,
        // SQLITE_CORRUPT y SQLITE_NOTADB.
        SqliteException { SqliteErrorCode: 11 or 26 } =>
            $"Los datos guardados en {options.Database} están dañados y no se pueden abrir. No se ha tocado nada. Aparta ese fichero " +
            "(y los que empiezan igual), abre la aplicación y restaura en Ajustes tu última copia de seguridad.",
        _ when PrivateFiles.IsDiskFull(error) =>
            $"No queda sitio en el disco para los datos de {options.DataDirectory}. No se ha tocado nada: libera espacio y vuelve a abrirlo.",
        SqliteException or UnauthorizedAccessException =>
            $"No se puede escribir en {options.DataDirectory}: {error.Message}",
        IOException => $"No se puede usar la carpeta de datos {options.DataDirectory}: {error.Message}",
        _ => null,
    };

    /// <summary>Se comprueba antes de abrir los datos, para no tener que deshacerlo.</summary>
    internal static bool IsFree(int port)
    {
        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            probe.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
