using System.IO.Ports;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Engine;

namespace ObdCarScan.Service.Session;

/// <summary>Cómo abrir el cable y cómo saber si sigue enchufado.</summary>
public interface ICableFactory
{
    IEcuBus Open(string port);

    bool IsPresent(string port);

    /// <summary>Puerto a usar si no se elige ninguno (el simulador).</summary>
    string? DefaultPort { get; }
}

public sealed class SerialCableFactory : ICableFactory
{
    public string? DefaultPort => null;

    public IEcuBus Open(string port) => EdiabasBus.OpenSerial(port);

    public bool IsPresent(string port) => OperatingSystem.IsWindows()
        ? SerialPort.GetPortNames().Contains(port, StringComparer.OrdinalIgnoreCase)
        : File.Exists(port);
}

public sealed class SimulatorCableFactory(SimulatedCable cable) : ICableFactory
{
    public const string PortName = "simulador";

    public SimulatedCable Cable => cable;

    public string? DefaultPort => PortName;

    public IEcuBus Open(string port) => cable.Unplugged
        ? throw new BusOpenException("El cable simulado está desenchufado.")
        : EdiabasBus.OpenVirtual(cable);

    public bool IsPresent(string port) => !cable.Unplugged;
}
