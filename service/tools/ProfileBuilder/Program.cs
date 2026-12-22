using ObdCarScan.Diagnostics;
using ObdCarScan.Diagnostics.Profile;

// obd-carscan-profile [--from bmw.sqlite] [--out perfil.sqlite] [--keep]
string? from = null;
var output = DataPaths.DefaultProfilePath();
var keep = false;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--from" when i + 1 < args.Length:
            from = args[++i];
            break;
        case "--out" when i + 1 < args.Length:
            output = args[++i];
            break;
        case "--keep":
            keep = true;
            break;
        default:
            Console.Error.WriteLine("Uso: obd-carscan-profile [--from bmw.sqlite] [--out perfil.sqlite] [--keep]");
            return 2;
    }
}

var work = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!, "descarga");
var downloaded = false;
try
{
    string sha;
    if (from is null)
    {
        Console.WriteLine($"Descargando bmw-unified-db (unos 135 MB) en {work}");
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        var lastStep = "";
        var progress = new SynchronousProgress<DownloadProgress>(p =>
        {
            if (p.Step != lastStep || p.Total is null)
            {
                lastStep = p.Step;
                Console.WriteLine($"  {p.Step}");
            }
        });
        (from, sha) = await ProfileDownloader.DownloadAsync(http, work, progress);
        downloaded = true;
    }
    else
    {
        Console.WriteLine($"Usando {from}");
        sha = await ProfileDownloader.HashFileAsync(from);
        if (sha != ProfileDownloader.Release.DatabaseSha256)
        {
            Console.WriteLine($"  Aviso: no es la versión {ProfileDownloader.Release.Version} con la que se comprobó el " +
                "programa. Las traducciones que no cuadren no se usarán y no se podrá borrar averías.");
        }
    }

    var result = ProfileBuilder.Build(from, output, sha, new SynchronousProgress<string>(s => Console.WriteLine($"  {s}")));
    Console.WriteLine($"Perfil: {output}");
    Console.WriteLine($"  {result.Variants} variantes ({result.ImmatureVariants} inmaduras), " +
                      $"{result.Faults} averías, {result.Parameters} parámetros, {result.Bytes / 1e6:F1} MB");
    Console.WriteLine("Contiene datos de BMW: no lo compartas ni lo subas a ningún repositorio.");
    return 0;
}
catch (Exception e) when (e is IOException or InvalidDataException or HttpRequestException or TaskCanceledException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 1;
}
finally
{
    if (downloaded && !keep && Directory.Exists(work))
    {
        Directory.Delete(work, recursive: true);
    }
}

internal sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
