using System.Globalization;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Service.Ports;

/// <summary>Lo que Linux dice de cada puerto sin abrirlo y, si no se pudo abrir, por qué (T-107).</summary>
/// <param name="root">Raíz del sistema de ficheros (otra en las pruebas).</param>
/// <param name="canAccess">Si se puede leer y escribir el dispositivo.</param>
/// <param name="tryOpen">Abre y cierra el dispositivo; devuelve el <c>errno</c>, o 0 si se abrió.</param>
public sealed class LinuxPortScanner(
    string root = "/", Func<string, bool>? canAccess = null, Func<string, int>? tryOpen = null) : IPortScanner
{
    public const string UdevRulePath = "etc/udev/rules.d/99-kdcan.rules";

    public const string UdevRule =
        """ACTION=="add", SUBSYSTEM=="usb-serial", DRIVER=="ftdi_sio", ATTR{latency_timer}="1" """;

    private const string DialoutCommand = "sudo usermod -aG dialout \"$USER\"";

    private const string AddToDialout =
        "Tu usuario no puede abrir el puerto. Añádelo al grupo dialout y después reinicia el ordenador.";

    private const string RestartForDialout =
        "Tu usuario ya está en el grupo dialout, pero esta sesión es de antes y todavía no lo sabe. Reinicia el ordenador.";

    private readonly Func<string, bool> _canAccess = canAccess ?? LinuxFiles.CanReadAndWrite;
    private readonly Func<string, int> _tryOpen = tryOpen ?? LinuxFiles.TryOpen;

    public PortReport Scan()
    {
        var ttys = Path.Combine(root, "sys/class/tty");
        var names = Directory.Exists(ttys)
            ? Directory.EnumerateFileSystemEntries(ttys).Select(Path.GetFileName)
                .Where(n => n!.StartsWith("ttyUSB", StringComparison.Ordinal) || n.StartsWith("ttyACM", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).ToList()
            : [];
        var stable = names.Count > 0 ? StableNames() : [];
        var users = names.Count > 0 ? UsersByDevice() : [];
        var ports = names
            .Select(n => Describe(n!, stable.GetValueOrDefault(n!), users.GetValueOrDefault("/dev/" + n) ?? []))
            .ToList();
        return new PortReport(ports, SystemAdvice(ports));
    }

    public string? WhyNotYet(string port, CableKind kind)
    {
        if (Find(port) is not { } found)
        {
            return null;
        }

        return found.Users.Count > 0 ? InUse(kind, found.Users)
            : found.Accessible ? null
            : AccessAdvice().Text;
    }

    public string WhyItFailed(string port, CableKind kind)
    {
        if (WhyNotYet(port, kind) is { } reason)
        {
            return reason;
        }

        var error = _tryOpen(Path.Combine(root, port.TrimStart('/')));
        return error switch
        {
            LinuxFiles.Busy =>
                $"Otro programa está usando el {kind.Word()}, y no se puede ver cuál. Cierra los demás programas de diagnosis o de " +
                $"puertos serie. Si acabas de enchufar el {kind.Word()}, espera unos segundos.",
            LinuxFiles.AccessDenied or LinuxFiles.NotPermitted => AccessAdvice().Text,
            LinuxFiles.NoEntry or LinuxFiles.NoDevice or LinuxFiles.NoDeviceOrAddress => $"El {kind.Word()} ya no está en el USB.",
            LinuxFiles.InputOutput => $"El {kind.Word()} no responde en el USB. Desenchúfalo y vuelve a enchufarlo.",
            0 => $"No se pudo abrir el {kind.Word()}. Vuelve a intentarlo; si sigue igual, desenchúfalo y vuelve a enchufarlo.",
            _ => $"No se pudo abrir el {kind.Word()} (error {error} del sistema). Desenchúfalo y vuelve a enchufarlo.",
        };
    }

    private static string InUse(CableKind kind, IReadOnlyList<PortUser> users) =>
        $"El {kind.Word()} lo está usando otro programa: {string.Join(", ", users.Select(u => $"«{u.Name}» (proceso {u.ProcessId})"))}. " +
        "Ciérralo y vuelve a intentarlo: dos programas a la vez se quitan las respuestas.";

    private PortInfo? Find(string port) => Scan().Ports.FirstOrDefault(p => p.Is(port));

    private PortInfo Describe(string name, string? stablePath, IReadOnlyList<PortUser> users)
    {
        var device = LinuxFiles.RealPath(Path.Combine(root, "sys/class/tty", name, "device"));
        var usb = UsbDevice(device);
        string? Property(string file) => usb is null ? null : Read(Path.Combine(usb, file));

        var usbId = Property("idVendor") is { } vendor && Property("idProduct") is { } product ? $"{vendor}:{product}" : null;
        var revision = Revision(Property("bcdDevice"));
        var serial = Property("serial");
        var description = string.Join(' ', new[] { Property("manufacturer"), Property("product") }.OfType<string>());
        var driver = device is null ? null : LinkName(Path.Combine(device, "driver"));
        var latency = int.TryParse(Read(Path.Combine(root, "sys/bus/usb-serial/devices", name, "latency_timer")), out var ms)
            ? ms
            : (int?)null;
        var accessible = _canAccess(Path.Combine(root, "dev", name));

        var (chip, chipAdvice) = UsbChip.Describe(usbId, revision, serial, description);
        var kind = UsbChip.IsObdLink(description) ? CableKind.Obd : CableKind.KDcan;
        List<PortAdvice> advice = [];
        if (users.Count > 0)
        {
            advice.Add(new PortAdvice("error", InUse(kind, users)));
        }

        if (!accessible)
        {
            advice.Add(AccessAdvice());
        }

        advice.AddRange(chipAdvice);
        if (driver == "ftdi_sio" && latency is > 1)
        {
            advice.Add(new PortAdvice("warning",
                $"La latencia del chip es {latency} ms; con 1 ms se lee más deprisa. Pon la regla de udev, desenchufa el {kind.Word()} y " +
                "vuelve a enchufarlo.",
                RuleCommand));
        }

        return new PortInfo("/dev/" + name, stablePath, chip, usbId, revision, description.Length == 0 ? null : description,
            serial, driver, latency, accessible, users, advice);
    }

    private static string RuleCommand =>
        $"echo '{UdevRule.Trim()}' | sudo tee /{UdevRulePath} && sudo udevadm control --reload";

    /// <summary>«0600» → «6.00», como lo escriben las hojas de datos y <c>lsusb</c>.</summary>
    private static string? Revision(string? bcd) => bcd is { Length: 4 } && bcd.All(char.IsAsciiDigit)
        ? $"{int.Parse(bcd[..2], CultureInfo.InvariantCulture)}.{bcd[2..]}"
        : bcd;

    private PortAdvice AccessAdvice() => InDialoutAlready()
        ? new PortAdvice("error", RestartForDialout)
        : new PortAdvice("error", AddToDialout, DialoutCommand);

    /// <summary>El grupo ya se ha concedido, pero este proceso empezó antes: hasta reiniciar no cuenta.</summary>
    private bool InDialoutAlready()
    {
        var group = ReadLines("etc/group").Select(l => l.Split(':')).FirstOrDefault(f => f.Length >= 4 && f[0] == "dialout");
        return group is not null && group[3].Split(',').Contains(Environment.UserName);
    }

    private List<PortAdvice> SystemAdvice(IReadOnlyList<PortInfo> ports)
    {
        var advice = new List<PortAdvice>();
        if (ports.Count == 0)
        {
            advice.Add(new PortAdvice("info",
                "No hay ningún puerto USB serie. Enchufa a un USB del ordenador el cable K+DCAN, si vas a leer un BMW, o el adaptador OBD, si " +
                "es el Škoda: aparecerá aquí en unos segundos."));
        }

        // En Ubuntu 24.04 no se queda con los chips de FTDI, pero en otros sistemas sí, y también con los CH340.
        if (ProcessNames().Contains("brltty"))
        {
            advice.Add(new PortAdvice("warning",
                "brltty (el programa de las líneas braille) está en marcha y puede quedarse con el cable. Si no usas una línea " +
                "braille, desinstálalo.",
                "sudo apt remove brltty"));
        }

        if (!File.Exists(Path.Combine(root, UdevRulePath)) && ports.Any(p => p.Driver == "ftdi_sio" && p.LatencyMs is null or 1))
        {
            advice.Add(new PortAdvice("info", "Falta la regla de udev que fija la latencia del chip a 1 ms.", RuleCommand));
        }

        return advice;
    }

    private IEnumerable<string> Processes()
    {
        var proc = Path.Combine(root, "proc");
        return Directory.Exists(proc)
            ? Directory.EnumerateDirectories(proc).Where(d => Path.GetFileName(d).All(char.IsAsciiDigit))
            : [];
    }

    private HashSet<string> ProcessNames() => Processes()
        .Select(d => Read(Path.Combine(d, "comm")))
        .OfType<string>()
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Qué programas, además de este, tienen abierto cada puerto. Sin ser administrador solo se ven los del propio usuario.
    /// </summary>
    private Dictionary<string, List<PortUser>> UsersByDevice()
    {
        var users = new Dictionary<string, List<PortUser>>(StringComparer.Ordinal);
        foreach (var process in Processes())
        {
            var id = int.Parse(Path.GetFileName(process), CultureInfo.InvariantCulture);
            if (id == Environment.ProcessId)
            {
                continue;
            }

            foreach (var device in OpenDevices(process).Distinct(StringComparer.Ordinal))
            {
                if (!users.TryGetValue(device, out var list))
                {
                    users[device] = list = [];
                }

                list.Add(new PortUser(id, Read(Path.Combine(process, "comm")) ?? "?"));
            }
        }

        return users;
    }

    private static List<string> OpenDevices(string process)
    {
        try
        {
            return [.. Directory.EnumerateFileSystemEntries(Path.Combine(process, "fd"))
                .Select(LinuxFiles.ReadLink)
                .OfType<string>()
                .Where(t => t.StartsWith("/dev/tty", StringComparison.Ordinal))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // De otro usuario, o acaba de terminar.
            return [];
        }
    }

    /// <summary>Nombre del dispositivo → enlace estable de <c>/dev/serial/by-id</c>.</summary>
    private Dictionary<string, string> StableNames()
    {
        var byId = Path.Combine(root, "dev/serial/by-id");
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Directory.Exists(byId))
        {
            return names;
        }

        foreach (var link in Directory.EnumerateFileSystemEntries(byId))
        {
            if (LinuxFiles.RealPath(link) is { } target)
            {
                names.TryAdd(Path.GetFileName(target), "/dev/serial/by-id/" + Path.GetFileName(link));
            }
        }

        return names;
    }

    /// <summary>El dispositivo USB (con idVendor) del que cuelga la interfaz serie.</summary>
    private static string? UsbDevice(string? device)
    {
        for (var i = 0; device is not null && i < 5; i++, device = Path.GetDirectoryName(device))
        {
            if (File.Exists(Path.Combine(device, "idVendor")))
            {
                return device;
            }
        }

        return null;
    }

    private IEnumerable<string> ReadLines(string relative) => Read(Path.Combine(root, relative))?.Split('\n') ?? [];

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

    private static string? LinkName(string path) =>
        LinuxFiles.RealPath(path) is { } target ? Path.GetFileName(target) : null;
}
