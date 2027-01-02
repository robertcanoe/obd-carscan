using System.Diagnostics;
using ObdCarScan.CableSimulator;
using ObdCarScan.DemoData;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;

namespace ObdCarScan.CableBridge;

/// <summary>Lo que hay detrás del chip USB.</summary>
internal interface IPlug
{
    /// <summary>Lo que llega del ordenador.</summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>El siguiente byte que va hacia el ordenador, o null si de momento no hay más.</summary>
    byte? Next();

    /// <summary>Un rato sin que llegue nada.</summary>
    void Idle();

    void Obey(string order);
}

/// <summary>El cable K+DCAN. Su microcontrolador espera el telegrama entero antes de mandarlo al coche.</summary>
internal sealed class CablePlug : IPlug
{
    private readonly SimulatedCable _cable;
    private readonly Action<string> _note;
    private readonly List<byte> _pending = [];
    private readonly Stopwatch _last = Stopwatch.StartNew();
    private readonly byte[] _one = new byte[1];

    public CablePlug(CarModel model, Action<string> note)
    {
        _note = note;
        _cable = new SimulatedCable(DemoProfile.CreateCar(model)) { ResponseDelay = TimeSpan.FromMilliseconds(4) };
        _cable.Open();
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        _last.Restart();
        _pending.AddRange(data);
        while (Length() is { } length && _pending.Count >= length)
        {
            var frame = _pending.Take(length).ToArray();
            _pending.RemoveRange(0, length);
            _note("PC " + Convert.ToHexString(frame));
            _cable.Write(frame);
        }
    }

    public byte? Next() => _cable.Read(_one, 0, 0) ? _one[0] : null;

    public void Idle()
    {
        if (_pending.Count > 0 && _last.ElapsedMilliseconds > 500)
        {
            _note("SUELTO " + Convert.ToHexString([.. _pending]));
            _pending.Clear();
        }
    }

    public void Obey(string order)
    {
        if (order == "perder")
        {
            _cable.Losing = 1;
            return;
        }

        _cable.NoVehicleSupply = order == "suelto";
        _cable.IgnitionOn = order is "contacto" or "motor";
        _cable.Car.EngineRunning = order == "motor";
    }

    /// <summary>BMW-FAST: la longitud va en los seis bits bajos del primer byte o, si son cero, en el cuarto.</summary>
    private int? Length() =>
        _pending.Count < 4 ? null
        : (_pending[0] & 0x3F) is > 0 and var small ? small + 4
        : _pending[3] + 5;
}

/// <summary>Un adaptador OBD que, como uno de verdad, sigue escuchando un segundo después de cada respuesta.</summary>
internal sealed class AdapterPlug : IPlug
{
    private readonly SimulatedAdapter _adapter;
    private readonly IAdapterPort _port;
    private readonly byte[] _one = new byte[1];

    public AdapterPlug(CarModel model, Action<string> note)
    {
        _adapter = new SimulatedAdapter(DemoProfile.CreateCar(model))
        {
            ResponseDelay = TimeSpan.FromMilliseconds(4),
            Listens = TimeSpan.FromSeconds(1),
            LineHeard = line => note("PC " + (line.Length == 0 ? "(nada)" : line)),
        };
        _port = _adapter.Open(_adapter.Speed);
    }

    public void Write(ReadOnlySpan<byte> data) => _port.Write(data);

    public byte? Next() => _port.Read(_one, 0) > 0 ? _one[0] : null;

    public void Idle()
    {
    }

    public void Obey(string order)
    {
        if (order == "perder")
        {
            _adapter.Mishears = letter =>
            {
                _adapter.Mishears = null;
                return (char)(letter ^ 1);
            };
            return;
        }

        _adapter.InCar = order != "suelto";
        _adapter.IgnitionOn = order is "contacto" or "motor";
        _adapter.Car.EngineRunning = order == "motor";
    }
}
