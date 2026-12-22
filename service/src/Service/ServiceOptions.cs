using ObdCarScan.Diagnostics;

namespace ObdCarScan.Service;

public sealed record ServiceOptions
{
    public const int DefaultPort = 8720;

    public int Port { get; init; } = DefaultPort;

    /// <summary>Carpeta con la base de datos propia y el perfil.</summary>
    public string DataDirectory { get; init; } = DataPaths.DefaultDirectory();

    public string? ProfilePath { get; init; }

    /// <summary>Coche y cable simulados: la interfaz lo muestra siempre y usa otra base de datos.</summary>
    public bool Simulate { get; init; }

    public bool OpenBrowser { get; init; } = true;

    /// <summary>Origen adicional permitido (el servidor de desarrollo de la interfaz).</summary>
    public string? DevOrigin { get; init; }

    /// <summary>Clave de sesión fija, solo para las pruebas.</summary>
    public string? FixedKey { get; init; }

    public string Profile => ProfilePath ?? Path.Combine(DataDirectory, "perfil-e90.sqlite");

    public string Database => Path.Combine(DataDirectory, Simulate ? "simulador.sqlite" : "obd-carscan.sqlite");

    public static string Usage =>
        """
        Uso: obd-carscan [opciones]

          --port N          puerto local (por defecto 8720); solo escucha en 127.0.0.1
          --data RUTA       carpeta de datos
          --profile RUTA    perfil del E90 (por defecto, en la carpeta de datos)
          --simulate        sin coche: cable y centralitas simulados, con datos inventados
          --no-browser      no abrir el navegador
          --dev-origin URL  permitir además el servidor de desarrollo de la interfaz
        """;

    public static ServiceOptions Parse(string[] args)
    {
        var options = new ServiceOptions();
        for (var i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length
                ? args[++i]
                : throw new ArgumentException($"Falta el valor de {args[i]}.");
            options = args[i] switch
            {
                "--port" => options with { Port = int.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture) },
                "--data" => options with { DataDirectory = Path.GetFullPath(Value()) },
                "--profile" => options with { ProfilePath = Path.GetFullPath(Value()) },
                "--simulate" => options with { Simulate = true },
                "--no-browser" => options with { OpenBrowser = false },
                "--dev-origin" => options with { DevOrigin = Value().TrimEnd('/') },
                // ASP.NET y la generación de OpenAPI añaden argumentos propios.
                var other when other.StartsWith("--environment", StringComparison.Ordinal)
                    || other.StartsWith("--applicationName", StringComparison.Ordinal)
                    || other.StartsWith("--contentRoot", StringComparison.Ordinal) => options,
                var other => throw new ArgumentException($"Opción desconocida: {other}"),
            };
        }

        return options;
    }
}
