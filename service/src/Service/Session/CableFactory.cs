using System.IO.Ports;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Engine;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Session;

/// <summary>No hay un cable con el que conectar, o hay que decir cuál es.</summary>
public sealed class NoCableException(string message) : Exception(message);

/// <summary>Cómo elegir y abrir el cable, y cómo saber si sigue enchufado.</summary>
public interface ICableFactory
{
    /// <param name="requested">El puerto que ha elegido el usuario, o null si solo ha pedido conectar.</param>
    /// <param name="current">El que ya se está usando o buscando, si lo hay.</param>
    /// <exception cref="NoCableException">No hay ninguno, no existe o no se sabe cuál es.</exception>
    string Choose(string? requested, string? current);

    IEcuBus Open(string port);

    bool IsPresent(string port);
}

/// <summary>Un cable de verdad en un puerto serie del ordenador.</summary>
/// <param name="open">Abre el puerto (otro en las pruebas).</param>
/// <param name="present">Si el puerto existe.</param>
public sealed class SerialCableFactory(
    IPortScanner ports, SettingsStore settings, Func<string, IEcuBus>? open = null, Func<string, bool>? present = null)
    : ICableFactory
{
    /// <summary>El último cable elegido. Es de este ordenador: no se restaura con una copia.</summary>
    public const string SettingKey = "cable.port";

    private readonly Func<string, IEcuBus> _open = open ?? EdiabasBus.OpenSerial;
    private readonly Func<string, bool> _present = present ?? Exists;

    public string Choose(string? requested, string? current)
    {
        var found = ports.Scan().Ports;
        var candidates = found.Where(p => p.SaysFtdi).ToList();
        if (requested is null && current is not null)
        {
            // El mismo de antes, aunque ahora no se vea. Salvo que en su lugar haya otro: entonces lo han cambiado.
            return candidates is [var changed] && !found.Any(p => p.Is(current)) ? changed.BestPath : current;
        }

        if (requested is not null)
        {
            // Solo se abre un puerto serie USB de los que hay: nunca un fichero cualquiera.
            var chosen = found.FirstOrDefault(p => p.Is(requested))
                ?? throw new NoCableException("Ese cable ya no está en el USB. Enchúfalo y vuelve a intentarlo.");
            settings.Set(SettingKey, chosen.BestPath);
            return chosen.BestPath;
        }

        if (settings.Get<string>(SettingKey) is { } last && found.FirstOrDefault(p => p.Is(last)) is { } known)
        {
            return known.BestPath;
        }

        return (candidates, found.Count) switch
        {
            ([var only], _) => only.BestPath,
            (_, 0) => throw new NoCableException("No se ve ningún cable. Enchúfalo a un USB del ordenador y vuelve a intentarlo."),
            ([], _) => throw new NoCableException(
                "Ninguno de los puertos USB parece un cable K+DCAN con chip FTDI. Si uno es el tuyo, elígelo en Conexión con " +
                "«Usar este cable»."),
            _ => throw new NoCableException("Hay varios cables. Elige el del coche en Conexión, con «Usar este cable»."),
        };
    }

    public IEcuBus Open(string port)
    {
        if (ports.WhyNotYet(port) is { } reason)
        {
            throw new BusOpenException(reason);
        }

        try
        {
            return _open(port);
        }
        catch (BusOpenException e)
        {
            throw new BusOpenException(ports.WhyItFailed(port), e);
        }
    }

    public bool IsPresent(string port) => _present(port);

    private static bool Exists(string port) => OperatingSystem.IsWindows()
        ? SerialPort.GetPortNames().Contains(port, StringComparer.OrdinalIgnoreCase)
        : File.Exists(port);
}

/// <param name="writes">Por defecto, cerrado: en el simulador tampoco se escribe.</param>
public sealed class SimulatorCableFactory(SimulatedCable cable, WriteLock? writes = null) : ICableFactory
{
    public const string PortName = "simulador";

    public SimulatedCable Cable => cable;

    public string Choose(string? requested, string? current) => PortName;

    public IEcuBus Open(string port) => cable.Unplugged
        ? throw new BusOpenException("El cable simulado está desenchufado.")
        : EdiabasBus.OpenVirtual(cable, writes);

    public bool IsPresent(string port) => !cable.Unplugged || cable.StillListed;
}
