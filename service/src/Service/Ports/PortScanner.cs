using System.IO.Ports;
using System.Runtime.InteropServices;

namespace ObdCarScan.Service.Ports;

/// <param name="Level">ok, info, warning o error.</param>
public sealed record PortAdvice(string Level, string Text, string? Command = null);

public sealed record PortInfo(
    string Path, string? StablePath, string Chip, string? UsbId, string? Product, string? Driver, int? LatencyMs,
    bool Accessible, IReadOnlyList<PortAdvice> Advice);

public sealed record PortReport(IReadOnlyList<PortInfo> Ports, IReadOnlyList<PortAdvice> System);

public interface IPortScanner
{
    PortReport Scan();
}

/// <summary>Lo que se puede saber de cada puerto sin abrirlo (T-107).</summary>
/// <param name="root">Raíz del sistema de ficheros (otra en las pruebas).</param>
/// <param name="canAccess">Si se puede leer y escribir el dispositivo.</param>
public sealed class LinuxPortScanner(string root = "/", Func<string, bool>? canAccess = null) : IPortScanner
{
    public const string UdevRulePath = "etc/udev/rules.d/99-kdcan.rules";

    public const string UdevRule =
        """ACTION=="add", SUBSYSTEM=="usb-serial", DRIVER=="ftdi_sio", ATTR{latency_timer}="1" """;

    private readonly Func<string, bool> _canAccess = canAccess ?? Access;

    public PortReport Scan()
    {
        var ttys = System.IO.Path.Combine(root, "sys/class/tty");
        var names = Directory.Exists(ttys)
            ? Directory.EnumerateFileSystemEntries(ttys).Select(System.IO.Path.GetFileName)
                .Where(n => n!.StartsWith("ttyUSB", StringComparison.Ordinal) || n.StartsWith("ttyACM", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).ToList()
            : [];
        var stable = StableNames();
        var ports = names.Select(n => Describe(n!, stable.GetValueOrDefault(n!))).ToList();
        return new PortReport(ports, SystemAdvice(ports));
    }

    private PortInfo Describe(string name, string? stablePath)
    {
        var device = RealPath(System.IO.Path.Combine(root, "sys/class/tty", name, "device"));
        var usb = UsbDevice(device);
        var vendor = usb is null ? null : Read(System.IO.Path.Combine(usb, "idVendor"));
        var product = usb is null ? null : Read(System.IO.Path.Combine(usb, "idProduct"));
        var usbId = vendor is null || product is null ? null : $"{vendor}:{product}";
        var description = usb is null
            ? null
            : string.Join(' ', new[] { Read(System.IO.Path.Combine(usb, "manufacturer")), Read(System.IO.Path.Combine(usb, "product")) }
                .Where(s => s is not null));
        var driver = device is null ? null : LinkName(System.IO.Path.Combine(device, "driver"));
        var latency = int.TryParse(Read(System.IO.Path.Combine(root, "sys/bus/usb-serial/devices", name, "latency_timer")), out var ms)
            ? ms
            : (int?)null;
        var devicePath = "/dev/" + name;
        var accessible = _canAccess(System.IO.Path.Combine(root, "dev", name));

        var advice = new List<PortAdvice>();
        advice.Add(Chip(usbId, out var chip));
        if (!accessible)
        {
            advice.Add(new PortAdvice("error",
                "Tu usuario no puede abrir el puerto. Añádelo al grupo dialout, cierra la sesión y vuelve a entrar.",
                "sudo usermod -aG dialout \"$USER\""));
        }

        if (driver == "ftdi_sio" && latency is > 1)
        {
            advice.Add(new PortAdvice("warning",
                $"La latencia del chip es {latency} ms; debe ser 1. Crea la regla de udev, desenchufa el cable y vuelve a enchufarlo.",
                $"echo '{UdevRule.Trim()}' | sudo tee /{UdevRulePath} && sudo udevadm control --reload"));
        }

        return new PortInfo(devicePath, stablePath, chip, usbId,
            string.IsNullOrEmpty(description) ? null : description, driver, latency, accessible, advice);
    }

    private static PortAdvice Chip(string? usbId, out string chip)
    {
        switch (usbId)
        {
            case "0403:6001":
                chip = "FTDI FT232R";
                return new PortAdvice("ok",
                    "Chip FTDI, el de los cables K+DCAN fiables. Que sea un cable K+DCAN lo comprueba la conexión.");
            case { } id when id.StartsWith("0403:", StringComparison.Ordinal):
                chip = "FTDI";
                return new PortAdvice("info", "Chip FTDI distinto del FT232R habitual en los cables K+DCAN.");
            case "1a86:7523" or "1a86:5523":
                chip = "CH340";
                return new PortAdvice("warning",
                    "Chip CH340: suele ser un cable o adaptador barato, y su latencia no se puede ajustar. Se recomienda FTDI.");
            case "10c4:ea60":
                chip = "CP210x";
                return new PortAdvice("warning", "Chip CP210x: no es el de los cables K+DCAN recomendados.");
            case "067b:2303" or "067b:23a3":
                chip = "PL2303";
                return new PortAdvice("warning", "Chip PL2303: no es el de los cables K+DCAN recomendados.");
            default:
                chip = "Desconocido";
                return new PortAdvice("info", "Chip no reconocido. La prueba de conexión dirá si es un cable K+DCAN.");
        }
    }

    private List<PortAdvice> SystemAdvice(IReadOnlyList<PortInfo> ports)
    {
        var advice = new List<PortAdvice>();
        if (ports.Count == 0)
        {
            advice.Add(new PortAdvice("info",
                "No hay ningún puerto USB-serie. Conecta el cable K+DCAN; con «lsusb» debe aparecer como 0403:6001."));
        }

        var processes = ProcessNames();
        if (processes.Contains("brltty"))
        {
            advice.Add(new PortAdvice("warning",
                "brltty está en marcha y suele quedarse con los cables USB-serie. Si no usas una línea braille, desinstálalo.",
                "sudo apt remove brltty"));
        }

        if (processes.Contains("ModemManager"))
        {
            advice.Add(new PortAdvice("warning",
                "ModemManager puede sondear el cable y estropear la comunicación. Desactívalo si no usas un módem.",
                "sudo systemctl disable --now ModemManager"));
        }

        var rule = System.IO.Path.Combine(root, UdevRulePath);
        if (!File.Exists(rule) && ports.Any(p => p.Driver == "ftdi_sio"))
        {
            advice.Add(new PortAdvice("info",
                "Falta la regla de udev que fija la latencia del cable a 1 ms.",
                $"echo '{UdevRule.Trim()}' | sudo tee /{UdevRulePath} && sudo udevadm control --reload"));
        }

        return advice;
    }

    private HashSet<string> ProcessNames()
    {
        var proc = System.IO.Path.Combine(root, "proc");
        if (!Directory.Exists(proc))
        {
            return [];
        }

        return Directory.EnumerateDirectories(proc)
            .Where(d => System.IO.Path.GetFileName(d).All(char.IsAsciiDigit))
            .Select(d => Read(System.IO.Path.Combine(d, "comm")))
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Nombre del dispositivo → enlace estable de <c>/dev/serial/by-id</c>.</summary>
    private Dictionary<string, string> StableNames()
    {
        var byId = System.IO.Path.Combine(root, "dev/serial/by-id");
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(byId))
        {
            return names;
        }

        foreach (var link in Directory.EnumerateFileSystemEntries(byId))
        {
            if (RealPath(link) is { } target)
            {
                names.TryAdd(System.IO.Path.GetFileName(target), "/dev/serial/by-id/" + System.IO.Path.GetFileName(link));
            }
        }

        return names;
    }

    /// <summary>El dispositivo USB (con idVendor) del que cuelga la interfaz serie.</summary>
    private static string? UsbDevice(string? device)
    {
        for (var i = 0; device is not null && i < 5; i++, device = System.IO.Path.GetDirectoryName(device))
        {
            if (File.Exists(System.IO.Path.Combine(device, "idVendor")))
            {
                return device;
            }
        }

        return null;
    }

    private static string? Read(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? LinkName(string path) => RealPath(path) is { } target ? System.IO.Path.GetFileName(target) : null;

    private static string? RealPath(string path)
    {
        var resolved = realpath(path, IntPtr.Zero);
        if (resolved == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUTF8(resolved);
        }
        finally
        {
            free(resolved);
        }
    }

    private static bool Access(string path) => access(path, 4 | 2) == 0;

#pragma warning disable SYSLIB1054 // DllImport basta aquí y evita código no seguro.
    [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr realpath(string path, IntPtr resolved);

    [DllImport("libc")]
    private static extern void free(IntPtr pointer);

    [DllImport("libc", CharSet = CharSet.Ansi, BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern int access(string path, int mode);
#pragma warning restore SYSLIB1054
}

/// <summary>En Windows solo se conoce el nombre del puerto.</summary>
public sealed class WindowsPortScanner : IPortScanner
{
    public PortReport Scan()
    {
        var advice = new PortAdvice("info",
            "En el Administrador de dispositivos, comprueba que el cable es «USB Serial Port» de FTDI y fija su " +
            "temporizador de latencia en 1 ms (Propiedades → Configuración de puerto → Opciones avanzadas).");
        var ports = SerialPort.GetPortNames().Order(StringComparer.OrdinalIgnoreCase)
            .Select(name => new PortInfo(name, null, "Desconocido", null, null, null, null, true, [advice]))
            .ToList();
        return new PortReport(ports, ports.Count == 0
            ? [new PortAdvice("info", "No hay puertos COM. Conecta el cable y, si es FTDI, instala su controlador.")]
            : []);
    }
}
