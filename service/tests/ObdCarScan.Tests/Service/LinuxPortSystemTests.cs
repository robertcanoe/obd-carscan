using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Ports;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>
/// Lo que contesta el Linux de verdad al abrir un puerto, y lo que se le dice al usuario. Como administrador se puede abrir todo:
/// las que dependen de los permisos solo se comprueban con un usuario normal, como en la integración continua.
/// </summary>
public sealed class LinuxPortSystemTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("obd-carscan-puerto-").FullName;

    private static bool NormalUser => Environment.UserName != "root";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Explain(string device) => new LinuxPortScanner().WhyItFailed(device, CableKind.KDcan);

    [Fact]
    public void Un_dispositivo_que_ya_no_existe()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        Assert.Equal(LinuxFiles.NoEntry, LinuxFiles.TryOpen("/dev/ttyUSB250"));
        Assert.Equal("El cable ya no está en el USB.", Explain("/dev/ttyUSB250"));
    }

    [Fact]
    public void Un_puerto_sin_permiso()
    {
        if (!OperatingSystem.IsLinux() || !NormalUser)
        {
            return;
        }

        var file = Path.Combine(_folder, "ttyUSB0");
        File.WriteAllText(file, "");
        File.SetUnixFileMode(file, UnixFileMode.None);

        Assert.False(LinuxFiles.CanReadAndWrite(file));
        Assert.Equal(LinuxFiles.AccessDenied, LinuxFiles.TryOpen(file));
        Assert.Contains("reinicia el ordenador", Explain(file), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Así queda un puerto abierto por otro programa, y por este: .NET también lo pide en exclusiva.</summary>
    [Fact]
    public void Un_puerto_que_otro_tiene_en_exclusiva()
    {
        if (!OperatingSystem.IsLinux() || !NormalUser)
        {
            return;
        }

        using var terminal = new PseudoTerminal();
        Assert.Equal(0, LinuxFiles.TryOpen(terminal.Port));
        using var other = terminal.TakeExclusively();

        Assert.Equal(LinuxFiles.Busy, LinuxFiles.TryOpen(terminal.Port));
        Assert.StartsWith("Otro programa está usando el cable", Explain(terminal.Port), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_enlace_se_lee_sin_seguirlo_y_un_fichero_normal_no_es_un_enlace()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var link = Path.Combine(_folder, "enlace");
        File.CreateSymbolicLink(link, "/dev/ttyUSB250");

        Assert.Equal("/dev/ttyUSB250", LinuxFiles.ReadLink(link));
        Assert.Null(LinuxFiles.ReadLink("/etc/hostname"));
        Assert.Null(LinuxFiles.RealPath(link));
    }
}
