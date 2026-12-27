using ObdCarScan.Diagnostics;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service;

public sealed record ServiceOptions
{
    public const int DefaultPort = 8720;

    public int Port { get; init; } = DefaultPort;

    /// <summary>Se ha pedido ese puerto con <c>--port</c>: si está ocupado, no se usa otro sin decirlo.</summary>
    public bool PortChosen { get; init; }

    /// <summary>Abierto desde el menú de aplicaciones: la terminal se cierra al acabar.</summary>
    public bool FromMenu { get; init; }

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

    // Tiempos de las escrituras (sección 7.2). No hay opciones para cambiarlos: solo los ajustan las pruebas.

    /// <summary>Cuánto se observa la tensión antes de una escritura de servicio.</summary>
    public TimeSpan VoltageWindow { get; init; } = TimeSpan.FromSeconds(10);

    public TimeSpan VoltageSampling { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Cuánto vale la clave de una escritura preparada.</summary>
    public TimeSpan OperationKeyLifetime { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Espera entre una escritura y la relectura.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromSeconds(1);

    public string Profile => ProfilePath ?? Path.Combine(DataDirectory, DataPaths.ProfileFile);

    /// <summary>El perfil que dejaban las versiones que solo conocían el E90: ya no sirve.</summary>
    public string? OldProfile => ProfilePath is null ? Path.Combine(DataDirectory, "perfil-e90.sqlite") : null;

    public DataOrigin Origin => Simulate ? DataOrigin.Simulated : DataOrigin.Real;

    public string Database => Path.Combine(DataDirectory, Simulate ? "simulador.sqlite" : "obd-carscan.sqlite");

    public static string Usage =>
        """
        Uso: obd-carscan [opciones]

          --port N          puerto local (por defecto 8720); solo escucha en 127.0.0.1
          --data RUTA       carpeta de datos
          --profile RUTA    perfil con los datos de BMW (por defecto, en la carpeta de datos)
          --simulate        sin coche: cable y centralitas simulados, con datos inventados
          --no-browser      no abrir el navegador
          --menu            si no arranca, espera a que pulses Intro (lo usa el menú de aplicaciones)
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
                "--port" => options with
                {
                    Port = int.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture),
                    PortChosen = true,
                },
                "--menu" => options with { FromMenu = true },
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
