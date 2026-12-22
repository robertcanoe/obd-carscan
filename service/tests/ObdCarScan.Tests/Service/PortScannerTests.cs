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

        Serial("ttyUSB0", "0403", "6001", "ftdi_sio", latency: "16");
        Process(12, "brltty");

        var report = new LinuxPortScanner(_root, _ => false).Scan();

        var port = Assert.Single(report.Ports);
        Assert.Equal("/dev/ttyUSB0", port.Path);
        Assert.Equal("/dev/serial/by-id/usb-FTDI_prueba-if00-port0", port.StablePath);
        Assert.Equal("FTDI FT232R", port.Chip);
        Assert.Equal("0403:6001", port.UsbId);
        Assert.Equal("ftdi_sio", port.Driver);
        Assert.Equal(16, port.LatencyMs);
        Assert.False(port.Accessible);
        Assert.Contains(port.Advice, a => a.Level == "error" && a.Command!.Contains("dialout", StringComparison.Ordinal));
        Assert.Contains(port.Advice, a => a.Level == "warning" && a.Command!.Contains("latency_timer", StringComparison.Ordinal));
        Assert.Contains(report.System, a => a.Text.Contains("brltty", StringComparison.Ordinal));
        Assert.Contains(report.System, a => a.Text.Contains("udev", StringComparison.Ordinal));
    }

    [Fact]
    public void Cable_CH340_bien_configurado_avisa_del_chip()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Serial("ttyUSB1", "1a86", "7523", "ch341-uart", latency: null);
        Directory.CreateDirectory(Path.Combine(_root, "etc/udev/rules.d"));
        File.WriteAllText(Path.Combine(_root, LinuxPortScanner.UdevRulePath), LinuxPortScanner.UdevRule);

        var report = new LinuxPortScanner(_root, _ => true).Scan();

        var port = Assert.Single(report.Ports);
        Assert.Equal("CH340", port.Chip);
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

    private void Serial(string name, string vendor, string product, string driver, string? latency)
    {
        var usb = Path.Combine(_root, "sys/devices/usb1", name);
        var device = Path.Combine(usb, "1-1:1.0", name);
        Directory.CreateDirectory(device);
        File.WriteAllText(Path.Combine(usb, "idVendor"), vendor + "\n");
        File.WriteAllText(Path.Combine(usb, "idProduct"), product + "\n");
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

    private void Process(int id, string command)
    {
        var directory = Path.Combine(_root, "proc", id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "comm"), command + "\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
