using ObdCarScan.DemoData;

// Escribe el perfil inventado donde se indique, para arrancar el servicio en modo simulador sin datos de BMW:
//   dotnet run --project service/tools/DemoData -- /tmp/perfil-inventado.sqlite
//   obd-carscan --simulate --profile /tmp/perfil-inventado.sqlite
if (args.Length != 1)
{
    Console.Error.WriteLine("Uso: obd-carscan-demo-data <perfil.sqlite>");
    return 2;
}

DemoProfile.Write(args[0]);
Console.WriteLine($"Perfil inventado escrito en {args[0]}");
return 0;
