using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Ports;

namespace ObdCarScan.Tests.Support;

/// <summary>Los puertos USB serie de un ordenador inventado.</summary>
internal sealed class FakePorts : IPortScanner
{
    public const string Kdcan = "/dev/serial/by-id/usb-FTDI_FT232R_USB_UART_A9PRUEBA-if00-port0";
    public const string Another = "/dev/serial/by-id/usb-FTDI_FT232R_USB_UART_A9OTRO00-if00-port0";
    public const string Arduino = "/dev/serial/by-id/usb-1a86_USB_Serial-if00-port0";
    public const string ObdLink = "/dev/serial/by-id/usb-ScanTool.net_LLC_OBDLink_EX_PRUEBA-if00-port0";
    public const string AnotherObdLink = "/dev/serial/by-id/usb-ScanTool.net_LLC_OBDLink_EX_OTRO-if00-port0";

    public List<string> Plugged { get; } = [Kdcan];

    /// <summary>Lo que se diría antes de intentar abrirlo.</summary>
    public string? Blocked { get; set; }

    public PortReport Scan() => new([.. Plugged.Select((path, i) => new PortInfo(
        $"/dev/ttyUSB{i}", path, "FT232R", path == Arduino ? "1a86:7523" : path.Contains("OBDLink") ? "0403:6015" : "0403:6001", "6.00",
        path.Contains("OBDLink") ? "ScanTool.net LLC OBDLink EX" : null, null, "ftdi_sio", 1, true, [], []))], []);

    public string? WhyNotYet(string port, CableKind kind) => Blocked;

    public string WhyItFailed(string port, CableKind kind) => "No se pudo abrir (prueba).";
}
