using System.IO.Ports;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Service.Ports;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Session;

/// <summary>No hay un cable con el que conectar, o hay que decir cuál es.</summary>
public sealed class NoCableException(string message) : Exception(message);

/// <summary>Cómo elegir y abrir el cable de cada coche, y cómo saber si sigue enchufado.</summary>
public interface ICableFactory
{
    /// <param name="model">El coche: no todos usan el mismo cable.</param>
    /// <param name="requested">El puerto que ha elegido el usuario, o null si solo ha pedido conectar.</param>
    /// <param name="current">El que ya se está usando o buscando, si lo hay.</param>
    /// <exception cref="NoCableException">No hay ninguno, no existe o no se sabe cuál es.</exception>
    string Choose(CarModel model, string? requested, string? current);

    IEcuBus Open(CarModel model, string port);

    bool IsPresent(string port);
}

/// <summary>Un cable de verdad en un puerto serie del ordenador.</summary>
/// <param name="open">Abre el puerto (otro en las pruebas).</param>
/// <param name="present">Si el puerto existe.</param>
public sealed class SerialCableFactory(
    IPortScanner ports, SettingsStore settings, Func<CarModel, string, IEcuBus>? open = null, Func<string, bool>? present = null)
    : ICableFactory
{
    /// <summary>El último cable K+DCAN elegido. Es de este ordenador: no se restaura con una copia.</summary>
    public const string SettingKey = "cable.port";

    /// <summary>El último adaptador OBD elegido. Se guarda aparte: los dos pueden estar enchufados a la vez.</summary>
    public const string AdapterSettingKey = "adapter.port";

    private readonly Func<CarModel, string, IEcuBus> _open = open ?? OpenSerial;
    private readonly Func<string, bool> _present = present ?? Exists;

    private static IEcuBus OpenSerial(CarModel model, string port) => model.Cable == CableKind.Obd
        ? AdapterBus.OpenSerial(port, model)
        : EdiabasBus.OpenSerial(port);

    private static string KeyFor(CarModel model) => model.Cable == CableKind.Obd ? AdapterSettingKey : SettingKey;

    public string Choose(CarModel model, string? requested, string? current)
    {
        var found = ports.Scan().Ports;
        var candidates = found.Where(p => p.Suits(model.Cable)).ToList();
        if (requested is null && current is not null)
        {
            // El mismo de antes, aunque ahora no se vea. Salvo que en su lugar haya otro: entonces lo han cambiado.
            return candidates is [var changed] && !found.Any(p => p.Is(current)) ? changed.BestPath : current;
        }

        if (requested is not null)
        {
            // Solo se abre un puerto serie USB de los que hay: nunca un fichero cualquiera.
            var chosen = found.FirstOrDefault(p => p.Is(requested))
                ?? throw new NoCableException($"Ese {model.Cable.Word()} ya no está en el USB. Enchúfalo y vuelve a intentarlo.");
            if (model.Cable == CableKind.KDcan && chosen.SaysObdLink)
            {
                throw new NoCableException(OnlyAnAdapter);
            }

            settings.Set(KeyFor(model), chosen.BestPath);
            return chosen.BestPath;
        }

        if (settings.Get<string>(KeyFor(model)) is { } last && found.FirstOrDefault(p => p.Is(last)) is { } known)
        {
            return known.BestPath;
        }

        return candidates is [var only] ? only.BestPath : throw new NoCableException(WhyNone(model, found, candidates.Count));
    }

    private const string OnlyAnAdapter =
        "Lo que hay en el USB es un adaptador OBDLink, y con él no se leen los BMW: hace falta el cable K+DCAN.";

    private static string WhyNone(CarModel model, IReadOnlyList<PortInfo> found, int candidates) => model.Cable == CableKind.Obd
        ? found.Count == 0 ? "No se ve ningún adaptador. Enchúfalo a un USB del ordenador y vuelve a intentarlo."
            : candidates == 0 ? "Ninguno de los puertos USB se identifica como un OBDLink. Si uno es tu adaptador OBD, elígelo en " +
                "Conexión con «Usar este adaptador». El cable K+DCAN de los BMW no sirve para este coche."
            : "Hay varios adaptadores. Elige el del coche en Conexión, con «Usar este adaptador»."
        : found.Count == 0 ? "No se ve ningún cable. Enchúfalo a un USB del ordenador y vuelve a intentarlo."
            : candidates > 0 ? "Hay varios cables. Elige el del coche en Conexión, con «Usar este cable»."
            : found.All(p => p.SaysObdLink) ? OnlyAnAdapter
            : "Ninguno de los puertos USB parece un cable K+DCAN con chip FTDI. Si uno es el tuyo, elígelo en Conexión con " +
                "«Usar este cable».";

    public IEcuBus Open(CarModel model, string port)
    {
        if (ports.WhyNotYet(port, model.Cable) is { } reason)
        {
            throw new BusOpenException(reason);
        }

        try
        {
            return _open(model, port);
        }
        catch (NotAnAdapterException)
        {
            // El puerto está bien; lo que hay en él, no.
            throw;
        }
        catch (BusOpenException e)
        {
            throw new BusOpenException(ports.WhyItFailed(port, model.Cable), e);
        }
    }

    public bool IsPresent(string port) => _present(port);

    private static bool Exists(string port) => OperatingSystem.IsWindows()
        ? SerialPort.GetPortNames().Contains(port, StringComparer.OrdinalIgnoreCase)
        : File.Exists(port);
}

/// <summary>Los cables del simulador: cada uno en su propio puerto inventado y los dos siempre enchufados.</summary>
/// <param name="writes">Por defecto, cerrado: en el simulador tampoco se escribe.</param>
public sealed class SimulatorCableFactory(SimulatedCable cable, WriteLock? writes = null, SimulatedAdapter? adapter = null) : ICableFactory
{
    public const string PortName = "simulador";

    public const string AdapterPortName = "simulador OBD";

    public SimulatedCable Cable => cable;

    public SimulatedAdapter? Adapter => adapter;

    /// <summary>El coche simulado en el que está lo que usa ese modelo.</summary>
    public SimulatedCar? Car(CarModel model) => model.Cable == CableKind.Obd ? adapter?.Car : cable.Car;

    public string Choose(CarModel model, string? requested, string? current) =>
        model.Cable == CableKind.Obd ? AdapterPortName : PortName;

    public IEcuBus Open(CarModel model, string port)
    {
        if (model.Cable == CableKind.Obd)
        {
            return adapter is null or { Unplugged: true }
                ? throw new BusOpenException("El adaptador simulado está desenchufado.")
                : AdapterBus.OpenVirtual(adapter.Open, model);
        }

        return cable.Unplugged
            ? throw new BusOpenException("El cable simulado está desenchufado.")
            : EdiabasBus.OpenVirtual(cable, writes);
    }

    public bool IsPresent(string port) => port == AdapterPortName
        ? adapter is { } there && (!there.Unplugged || there.StillListed)
        : !cable.Unplugged || cable.StillListed;
}
