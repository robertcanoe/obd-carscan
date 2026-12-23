using System.Reflection;
using ObdCarScan.Service;
using ObdCarScan.Service.Launch;

// El generador de OpenAPI ejecuta este programa al compilar; no debe tocar el disco ni el cable.
if (Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider")
{
    await ServiceHost.Create(new ServiceOptions(), args: args, documentGeneration: true).RunAsync();
    return 0;
}

if (args.Contains("--help"))
{
    Console.WriteLine(ServiceOptions.Usage);
    return 0;
}

ServiceOptions options;
try
{
    options = ServiceOptions.Parse(args);
}
catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine(ServiceOptions.Usage);
    return 2;
}

var code = await Launcher.Run(options);
// El motor tiene un hilo que no es de fondo: si se quedara esperando al cable, sin esto el programa no terminaría nunca.
Environment.Exit(code);
return code;
