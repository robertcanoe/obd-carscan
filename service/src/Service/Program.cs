using System.Reflection;
using ObdCarScan.Service;
using ObdCarScan.Service.Storage;

// El generador de OpenAPI ejecuta este programa al compilar; no debe tocar el disco ni el cable.
var documentGeneration = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
if (args.Contains("--help"))
{
    Console.WriteLine(ServiceOptions.Usage);
    return 0;
}

ServiceOptions options;
try
{
    options = documentGeneration ? new ServiceOptions() : ServiceOptions.Parse(args);
}
catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine(ServiceOptions.Usage);
    return 2;
}

WebApplication app;
try
{
    app = ServiceHost.Create(options, args: documentGeneration ? args : [], documentGeneration: documentGeneration);
}
catch (Exception e) when (e is WrongDatabaseException or DataInUseException)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

if (!documentGeneration)
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        var url = ServiceHost.InterfaceUrl(app);
        Console.WriteLine();
        Console.WriteLine($"OBD CarScan {AppInfo.Version}{(options.Simulate ? " · SIMULADOR (datos inventados)" : "")}");
        Console.WriteLine($"Abre en el navegador: {url}");
        Console.WriteLine("Pulsa Ctrl+C para salir.");
        if (options.OpenBrowser)
        {
            ServiceHost.OpenBrowser(url);
        }
    });
}

try
{
    await app.RunAsync();
}
catch (IOException e) when (e.Message.Contains("address", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine($"El puerto {options.Port} está ocupado. ¿Ya está abierto? Usa --port para elegir otro.");
    return 1;
}

return 0;
