using System.IO.Ports;

namespace ObdCarScan.Service.Ports;

/// <summary>En Windows solo se conoce el nombre del puerto.</summary>
/// <param name="names">Los puertos COM (otros en las pruebas).</param>
/// <param name="tryOpen">Abre y cierra el puerto; lanza lo mismo que lanzaría Windows.</param>
public sealed class WindowsPortScanner(Func<string[]>? names = null, Action<string>? tryOpen = null) : IPortScanner
{
    private readonly Func<string[]> _names = names ?? SerialPort.GetPortNames;
    private readonly Action<string> _tryOpen = tryOpen ?? OpenAndClose;

    public PortReport Scan()
    {
        var advice = new PortAdvice("info",
            "En el Administrador de dispositivos, comprueba que el cable es «USB Serial Port» de FTDI y fija su " +
            "temporizador de latencia en 1 ms (Propiedades → Configuración de puerto → Opciones avanzadas).");
        var ports = _names().Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => new PortInfo(name, null, "Desconocido", null, null, null, null, null, null, true, [], [advice]))
            .ToList();
        return new PortReport(ports, ports.Count == 0
            ? [new PortAdvice("info", "No hay puertos COM. Conecta el cable y, si es FTDI, instala su controlador.")]
            : []);
    }

    /// <summary>Hasta intentar abrirlo, Windows no dice si está ocupado.</summary>
    public string? WhyNotYet(string port) => null;

    public string WhyItFailed(string port)
    {
        if (!_names().Contains(port, StringComparer.OrdinalIgnoreCase))
        {
            return "El cable ya no está en el USB.";
        }

        try
        {
            _tryOpen(port);
            return "No se pudo abrir el cable. Vuelve a intentarlo; si sigue igual, desenchúfalo y vuelve a enchufarlo.";
        }
        catch (UnauthorizedAccessException)
        {
            return "Otro programa está usando el cable. Ciérralo y vuelve a intentarlo.";
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ArgumentException)
        {
            return "El cable no responde en el USB. Desenchúfalo y vuelve a enchufarlo.";
        }
    }

    private static void OpenAndClose(string port)
    {
        using var serial = new SerialPort(port);
        serial.Open();
    }
}
