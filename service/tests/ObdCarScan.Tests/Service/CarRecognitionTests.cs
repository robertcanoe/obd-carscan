using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Session;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Qué coche está enchufado lo dice el propio coche: la electrónica del motor rechaza la pregunta de la otra generación.</summary>
public sealed class CarRecognitionTests : IDisposable
{
    private readonly SessionHarness _car = new();
    private readonly List<(string Id, bool Recognized)> _changes = [];

    public CarRecognitionTests() => _car.Cars.Changed += (model, recognized) => _changes.Add((model.Id, recognized));

    public void Dispose() => _car.Clean();

    private string[] Asked() => [.. _car.Asked.Select(a => $"{a.Address:X2} {Convert.ToHexString(a.Request)}")];

    [Fact]
    public void Con_el_E90_elegido_y_el_F31_enchufado_se_cambia_al_F31()
    {
        _car.Car = DemoProfile.CreateCar(CarModel.F31);

        _car.Session.Connect(SessionHarness.Port);

        // Una pregunta de cada manera, y ninguna más hasta saber si está parado.
        Assert.Equal(["12 1A80", "12 22F150"], Asked().Take(2));
        Assert.Equal(CarModel.F31, _car.Session.Model);
        Assert.Equal("d72n47a0", _car.Session.SgbdAt(0x12));
        Assert.Equal(ConnectionState.Connected, _car.Session.Snapshot.State);
        Assert.Equal([("f31", true)], _changes);
        // Y ya se le habla como a un F31: la tensión y la velocidad se leen con su servicio.
        _car.Pass(TimeSpan.FromSeconds(3));
        Assert.All(Asked().Skip(2), r => Assert.StartsWith("12 22", r, StringComparison.Ordinal));
        Assert.Equal(Motion.Stationary, _car.Session.Motion);
        Assert.NotNull(_car.Session.Snapshot.Voltage);
    }

    [Fact]
    public void Con_el_F31_elegido_y_el_E90_enchufado_se_cambia_al_E90()
    {
        _car.Cars.Select(CarModel.F31);
        _changes.Clear();

        _car.Session.Connect(SessionHarness.Port);

        Assert.Equal(["12 22F150", "12 1A80"], Asked().Take(2));
        Assert.Equal(CarModel.E90, _car.Session.Model);
        Assert.Equal("d71n47c0", _car.Session.SgbdAt(0x12));
        Assert.Equal([("e90", true)], _changes);
    }

    [Theory]
    [InlineData("e90", "12 1A80")]
    [InlineData("f31", "12 22F150")]
    public void Si_es_el_elegido_basta_una_pregunta(string id, string request)
    {
        var model = CarModel.Find(id)!;
        _car.Cars.Select(model);
        _changes.Clear();
        _car.Car = DemoProfile.CreateCar(model);

        _car.Session.Connect(SessionHarness.Port);

        Assert.Equal(request, Asked()[0]);
        Assert.Equal(1, Asked().Count(r => r is "12 1A80" or "12 22F150"));
        Assert.Empty(_changes);
    }

    /// <summary>Un coche callado no recibe el doble de preguntas por haber dos modelos: se alternan.</summary>
    [Fact]
    public void A_un_coche_que_calla_se_le_pregunta_una_vez_de_cada_manera()
    {
        _car.Outcome = (_, _) => ExchangeStatus.NoResponse;

        _car.Session.Connect(SessionHarness.Port);
        Assert.Equal(["12 1A80"], Asked());

        for (var i = 0; i < 40 && _car.Asked.Count < 4; i++)
        {
            _car.Pass(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(["12 1A80", "12 22F150", "12 1A80", "12 22F150"], Asked().Take(4));
        Assert.Equal(CarModel.E90, _car.Session.Model);
        Assert.Empty(_changes);
    }

    [Fact]
    public void Si_despierta_justo_cuando_se_pregunta_por_el_otro_tambien_se_reconoce()
    {
        _car.Car = DemoProfile.CreateCar(CarModel.F31);
        _car.Outcome = (_, _) => _car.Asked.Count <= 1 ? ExchangeStatus.NoResponse : ExchangeStatus.Ok;

        _car.Session.Connect(SessionHarness.Port);
        for (var i = 0; i < 40 && _car.Session.Snapshot.State != ConnectionState.Connected; i++)
        {
            _car.Pass(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(["12 1A80", "12 22F150"], Asked().Take(2));
        Assert.Equal(CarModel.F31, _car.Session.Model);
        Assert.Equal("d72n47a0", _car.Session.SgbdAt(0x12));
    }

    /// <summary>Un rechazo a las dos preguntas no dice qué coche es: no se cambia nada ni se inventa una variante.</summary>
    [Fact]
    public void Si_no_se_reconoce_ninguno_se_queda_el_elegido()
    {
        _car.Outcome = (_, _) => ExchangeStatus.Rejected;

        _car.Session.Connect(SessionHarness.Port);

        Assert.Equal(CarModel.E90, _car.Session.Model);
        Assert.Null(_car.Session.SgbdAt(0x12));
        Assert.Empty(_changes);
    }

    [Fact]
    public void Elegir_el_otro_suelta_el_cable_y_olvida_lo_que_se_sabia()
    {
        _car.Session.Connect(SessionHarness.Port);
        Assert.Equal("d71n47c0", _car.Session.SgbdAt(0x12));
        var asked = _car.Asked.Count;

        _car.Session.ChangeCar(CarModel.F31);

        Assert.Equal(CarModel.F31, _car.Session.Model);
        Assert.False(_car.Session.Snapshot.WantsConnection);
        Assert.Null(_car.Session.SgbdAt(0x12));
        Assert.Null(_car.Session.Vehicle);
        Assert.Null(_car.Session.Snapshot.Voltage);
        _car.Pass(TimeSpan.FromMinutes(1));
        Assert.Equal(asked, _car.Asked.Count);
    }

    [Fact]
    public void El_coche_elegido_se_recuerda()
    {
        _car.Cars.Select(CarModel.F31);

        Assert.Equal(CarModel.F31, new ObdCarScan.Service.Vehicle.CarSelection(_car.Settings, _car.Log).Current);
    }
}
