using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Ports;

namespace ObdCarScan.Tests.Service;

/// <summary>T-107: chip, latencia y permisos, sobre un árbol <c>/sys</c> falso.</summary>
public sealed class PortScannerTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("obd-carscan-sys-").FullName;

    [Fact]
    public void Cable_FTDI_con_latencia_alta_y_sin_permiso()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // El árbol de Linux usa enlaces simbólicos.
        }

        Serial("ttyUSB0", "0403", "6001", "ftdi_sio", latency: "16", revision: "0600", serial: "A9PRUEBA");
        Process(12, "brltty");

        var report = new LinuxPortScanner(_root, _ => false).Scan();

        var port = Assert.Single(report.Ports);
        Assert.Equal("/dev/ttyUSB0", port.Path);
        Assert.Equal("/dev/serial/by-id/usb-FTDI_prueba-if00-port0", port.StablePath);
        Assert.Equal("FT232R", port.Chip);
        Assert.Equal("0403:6001", port.UsbId);
        Assert.Equal("6.00", port.Revision);
        Assert.Equal("A9PRUEBA", port.Serial);
        Assert.Equal("ftdi_sio", port.Driver);
        Assert.Equal(16, port.LatencyMs);
        Assert.False(port.Accessible);
        Assert.Contains(port.Advice, a => a.Level == "error" && a.Command?.Contains("dialout", StringComparison.Ordinal) == true);
        // La regla se propone una sola vez, junto a la latencia que arregla.
        Assert.Contains(port.Advice, a => a.Level == "warning" && a.Command?.Contains("latency_timer", StringComparison.Ordinal) == true);
        Assert.Contains("brltty", Assert.Single(report.System).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Cable_CH340_bien_configurado_avisa_del_chip()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB1", "1a86", "7523", "ch341-uart", latency: null);
        Rule();

        var report = new LinuxPortScanner(_root, _ => true).Scan();

        var port = Assert.Single(report.Ports);
        Assert.Equal("CH340", port.Chip);
        Assert.False(port.SaysFtdi);
        Assert.Null(port.LatencyMs);
        Assert.True(port.Accessible);
        Assert.Single(port.Advice);
        Assert.Equal("warning", port.Advice[0].Level);
        Assert.Empty(report.System);
    }

    [Fact]
    public void Sin_cable_se_dice_que_no_hay_puertos()
    {
        var report = new LinuxPortScanner(_root, _ => true).Scan();
        Assert.Empty(report.Ports);
        Assert.Contains(report.System, a => a.Text.Contains("No hay ningún puerto", StringComparison.Ordinal));
    }

    [Fact]
    public void El_paquete_instala_la_misma_regla_que_se_aconseja()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "packaging/linux/99-kdcan.rules")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        var linux = Path.Combine(folder.FullName, "packaging/linux");
        var rules = File.ReadLines(Path.Combine(linux, "99-kdcan.rules"))
            .Where(line => line.Length > 0 && !line.StartsWith('#'));
        Assert.Equal(LinuxPortScanner.UdevRule.Trim(), Assert.Single(rules));
        Assert.Contains("regla=/" + LinuxPortScanner.UdevRulePath, File.ReadAllText(Path.Combine(linux, "instalar.sh")),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// El identificador lo llevan también las copias: la aplicación nunca lo presenta como prueba de que el chip sea bueno.
    /// </summary>
    [Theory]
    [InlineData("6001", "0600", "A9PRUEBA", "FT232R", "info", "no demuestra que sea auténtico")]
    [InlineData("6001", "0600", "A50285BI", "FT232R", "warning", "se repite en muchas copias")]
    [InlineData("6001", "0600", "a50285bi", "FT232R", "warning", "se repite en muchas copias")]
    [InlineData("6001", "0600", "00000000", "FT232R", "warning", "se repite en muchas copias")]
    [InlineData("6001", "0600", null, "FT232R", "warning", "no lleva número de serie")]
    [InlineData("6001", "0400", "A9PRUEBA", "FT232B", "warning", "no como el FT232R")]
    [InlineData("0000", "0600", "A9PRUEBA", "FTDI anulado", "warning", "le cambió el identificador a 0000")]
    [InlineData("6014", "0900", "FT1", "FT232H", "info", "no el FT232R habitual")]
    [InlineData("6015", "1000", "DM1", "FT-X", "info", "no el FT232R habitual")]
    public void Un_chip_de_FTDI_se_describe_sin_darlo_por_autentico(
        string product, string revision, string? serial, string chip, string level, string text)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB0", "0403", product, "ftdi_sio", latency: "1", revision, serial);

        var port = Assert.Single(new LinuxPortScanner(_root, _ => true).Scan().Ports);

        Assert.Equal(chip, port.Chip);
        Assert.True(port.SaysFtdi);
        var advice = Assert.Single(port.Advice);
        Assert.Equal(level, advice.Level);
        Assert.Contains(text, advice.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(port.Advice, a => a.Level == "ok");
    }

    [Fact]
    public void Si_otro_programa_tiene_el_puerto_se_dice_cual_es()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB0", "0403", "6001", "ftdi_sio", latency: "1", revision: "0600", serial: "A9PRUEBA");
        Process(824, "python3", "/dev/ttyUSB0", "/dev/null", "socket:[99]");
        Process(900, "minicom", "/dev/ttyUSB7");
        Process(Environment.ProcessId, "obd-carscan", "/dev/ttyUSB0");
        var scanner = new LinuxPortScanner(_root, _ => true);

        var port = Assert.Single(scanner.Scan().Ports);
        Assert.Equal(new PortUser(824, "python3"), Assert.Single(port.Users));
        Assert.Equal("error", port.Advice[0].Level);
        var reason = scanner.WhyNotYet("/dev/serial/by-id/usb-FTDI_prueba-if00-port0", CableKind.KDcan)!;
        Assert.Contains("«python3» (proceso 824)", reason, StringComparison.Ordinal);
        Assert.Equal(reason, scanner.WhyNotYet("/dev/ttyUSB0", CableKind.KDcan));
        Assert.DoesNotContain("minicom", reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(16, "Otro programa está usando el cable")]
    [InlineData(13, "Añádelo al grupo dialout")]
    [InlineData(2, "ya no está en el USB")]
    [InlineData(19, "ya no está en el USB")]
    [InlineData(5, "Desenchúfalo y vuelve a enchufarlo")]
    [InlineData(0, "Vuelve a intentarlo")]
    [InlineData(99, "error 99 del sistema")]
    public void Si_no_se_abre_se_explica_en_palabras(int error, string text)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB0", "0403", "6001", "ftdi_sio", latency: "1", revision: "0600", serial: "A9PRUEBA");
        var asked = new List<string>();
        var scanner = new LinuxPortScanner(_root, _ => true, path =>
        {
            asked.Add(path);
            return error;
        });

        var why = scanner.WhyItFailed("/dev/ttyUSB0", CableKind.KDcan);

        Assert.Contains(text, why, StringComparison.Ordinal);
        Assert.DoesNotContain("IFH", why, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(_root, "dev/ttyUSB0"), Assert.Single(asked));
        // Con el Škoda, lo mismo de su adaptador: hablarle del cable llevaría a enchufar el de los BMW.
        Assert.Equal(why.Replace("cable", "adaptador", StringComparison.Ordinal), scanner.WhyItFailed("/dev/ttyUSB0", CableKind.Obd));
    }

    [Fact]
    public void El_permiso_ya_concedido_pero_sin_reiniciar_se_distingue_del_que_falta()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB0", "0403", "6001", "ftdi_sio", latency: "1", revision: "0600", serial: "A9PRUEBA");
        Directory.CreateDirectory(Path.Combine(_root, "etc"));
        var scanner = new LinuxPortScanner(_root, _ => false);

        File.WriteAllText(Path.Combine(_root, "etc/group"), "root:x:0:\ndialout:x:20:otra\n");
        var missing = Assert.Single(scanner.Scan().Ports).Advice[0];
        Assert.Contains("Añádelo al grupo dialout y después reinicia", missing.Text, StringComparison.Ordinal);
        Assert.NotNull(missing.Command);

        File.WriteAllText(Path.Combine(_root, "etc/group"), $"root:x:0:\ndialout:x:20:otra,{Environment.UserName}\n");
        var granted = Assert.Single(scanner.Scan().Ports).Advice[0];
        Assert.Contains("ya está en el grupo dialout", granted.Text, StringComparison.Ordinal);
        Assert.Contains("Reinicia el ordenador", granted.Text, StringComparison.Ordinal);
        Assert.Null(granted.Command);
        Assert.Equal(granted.Text, scanner.WhyNotYet("/dev/ttyUSB0", CableKind.KDcan));
    }

    [Fact]
    public void ModemManager_no_se_menciona_porque_no_toca_estos_chips()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB0", "0403", "6001", "ftdi_sio", latency: "1", revision: "0600", serial: "A9PRUEBA");
        Rule();
        Process(12, "ModemManager");

        var report = new LinuxPortScanner(_root, _ => true).Scan();

        Assert.Empty(report.System);
        Assert.DoesNotContain(report.Ports[0].Advice, a => a.Text.Contains("ModemManager", StringComparison.Ordinal));
    }

    [Fact]
    public void En_Windows_se_distingue_el_puerto_ocupado_del_que_ya_no_esta()
    {
        WindowsPortScanner With(Exception? failure) => new(() => ["COM3"], _ =>
        {
            if (failure is not null)
            {
                throw failure;
            }
        });

        Assert.Contains("Otro programa", With(new UnauthorizedAccessException()).WhyItFailed("COM3", CableKind.KDcan), StringComparison.Ordinal);
        Assert.Contains("ya no está", With(null).WhyItFailed("COM9", CableKind.KDcan), StringComparison.Ordinal);
        Assert.Contains("no responde", With(new IOException()).WhyItFailed("com3", CableKind.KDcan), StringComparison.Ordinal);
        Assert.Equal("El adaptador ya no está en el USB.", With(null).WhyItFailed("COM9", CableKind.Obd));
    }

    private void Rule()
    {
        Directory.CreateDirectory(Path.Combine(_root, "etc/udev/rules.d"));
        File.WriteAllText(Path.Combine(_root, LinuxPortScanner.UdevRulePath), LinuxPortScanner.UdevRule);
    }

    /// <summary>Un OBDLink también lleva un chip de FTDI: se le reconoce por cómo se presenta.</summary>
    [Fact]
    public void Un_OBDLink_no_se_confunde_con_el_cable_de_los_BMW()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB0", "0403", "6015", "ftdi_sio", latency: "16", revision: "1000", serial: "PRUEBA", called: ("ScanTool.net LLC", "OBDLink EX"));

        var port = Assert.Single(new LinuxPortScanner(_root, _ => true).Scan().Ports);

        Assert.Equal(("OBDLink", "ScanTool.net LLC OBDLink EX"), (port.Chip, port.Product));
        Assert.True(port.SaysFtdi && port.SaysObdLink);
        Assert.Equal((true, false), (port.Suits(CableKind.Obd), port.Suits(CableKind.KDcan)));
        // La misma regla de udev le pone la latencia a 1 ms: le conviene igual que al cable.
        Assert.Contains(port.Advice, a => a.Command?.Contains("latency_timer", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(port.Advice, a => a.Text.Contains("copia", StringComparison.Ordinal));
        Assert.Contains(port.Advice, a => a.Text.Contains("desenchufa el adaptador", StringComparison.Ordinal));
    }

    private void Serial(
        string name, string vendor, string product, string driver, string? latency, string? revision = null, string? serial = null,
        (string Maker, string Product)? called = null)
    {
        var usb = Path.Combine(_root, "sys/devices/usb1", name);
        var device = Path.Combine(usb, "1-1:1.0", name);
        Directory.CreateDirectory(device);
        File.WriteAllText(Path.Combine(usb, "idVendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(usb, "idProduct"), product + "\n");
        if (revision is not null)
        {
            File.WriteAllText(Path.Combine(usb, "bcdDevice"), revision + "\n");
        }

        if (called is not null)
        {
            File.WriteAllText(Path.Combine(usb, "manufacturer"), called.Value.Maker + "\n");
            File.WriteAllText(Path.Combine(usb, "product"), called.Value.Product + "\n");
        }

        if (serial is not null)
        {
            File.WriteAllText(Path.Combine(usb, "serial"), serial + "\n");
        }

        var drivers = Path.Combine(_root, "sys/bus/usb-serial/drivers", driver);
        Directory.CreateDirectory(drivers);
        Directory.CreateSymbolicLink(Path.Combine(device, "driver"), drivers);
        var tty = Path.Combine(_root, "sys/class/tty", name);
        Directory.CreateDirectory(tty);
        Directory.CreateSymbolicLink(Path.Combine(tty, "device"), device);
        if (latency is not null)
        {
            var values = Path.Combine(_root, "sys/bus/usb-serial/devices", name);
            Directory.CreateDirectory(values);
            File.WriteAllText(Path.Combine(values, "latency_timer"), latency + "\n");
        }

        Directory.CreateDirectory(Path.Combine(_root, "dev/serial/by-id"));
        File.WriteAllText(Path.Combine(_root, "dev", name), "");
        if (vendor == "0403")
        {
            File.CreateSymbolicLink(Path.Combine(_root, "dev/serial/by-id/usb-FTDI_prueba-if00-port0"),
                Path.Combine(_root, "dev", name));
        }
    }

    private void Process(int id, string command, params string[] open)
    {
        var directory = Path.Combine(_root, "proc", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(Path.Combine(directory, "fd"));
        File.WriteAllText(Path.Combine(directory, "comm"), command + "\n");
        for (var i = 0; i < open.Length; i++)
        {
            File.CreateSymbolicLink(Path.Combine(directory, "fd", $"{i}"), open[i]);
        }
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
