using ObdCarScan.Service.Operations;

namespace ObdCarScan.Tests.Operations;

/// <summary>Las condiciones del coche: lo que falta o no tiene sentido cuenta como que no se cumple.</summary>
public sealed class CarConditionsTests
{
    private static readonly CarState Ready = new(13.6, 13.6, 0, 0, 0, 0, 1);

    private static string[] Unmet(params CarState[] observed) =>
        [.. CarConditions.Evaluate(observed, TimeSpan.FromSeconds(10)).Where(c => !c.Met).Select(c => c.Id)];

    [Fact]
    public void Parado_con_cargador_y_contacto_se_puede()
    {
        Assert.Empty(Unmet(Ready, Ready));
        Assert.Null(CarConditions.Unmet(Ready));
    }

    [Fact]
    public void Cada_condicion_se_comprueba_por_separado()
    {
        Assert.Equal(["voltage"], Unmet(Ready with { Volts = 12.9, SensorVolts = 12.9 }));
        Assert.Equal(["voltage"], Unmet(Ready with { Volts = 13.0 }, Ready with { Volts = 13.4 }));
        Assert.Equal(["voltage"], Unmet(Ready with { SensorVolts = 13.0 }));
        Assert.Equal(["engine"], Unmet(Ready with { Rpm = 830, RawRpm = 830 }));
        Assert.Equal(["engine"], Unmet(Ready with { RawRpm = 40 }));
        Assert.Equal(["speed"], Unmet(Ready with { Speed = 2, OtherSpeed = 1.6 }));
        Assert.Equal(["speed"], Unmet(Ready with { OtherSpeed = 0.6 }));
        Assert.Equal(["ignition"], Unmet(Ready with { Ignition = 0 }));
    }

    /// <summary>Basta con que falle una vez durante la observación.</summary>
    [Fact]
    public void Un_instante_malo_no_se_olvida()
    {
        Assert.Equal(["engine"], Unmet(Ready, Ready with { Rpm = 600, RawRpm = 600 }, Ready));
        Assert.Equal(["voltage"], Unmet(Ready with { Volts = 12.9, SensorVolts = 12.9 }, Ready with { Volts = 13.1 }));
    }

    [Fact]
    public void Lo_que_no_es_un_numero_o_es_imposible_no_vale()
    {
        Assert.Equal(["voltage"], Unmet(Ready with { Volts = double.NaN }));
        Assert.Equal(["voltage"], Unmet(Ready with { Volts = 25.5, SensorVolts = 25.5 }));
        Assert.Equal(["engine"], Unmet(Ready with { Rpm = double.NaN }));
        Assert.Equal(["engine"], Unmet(Ready with { RawRpm = 16_383 }));
        Assert.Equal(["speed"], Unmet(Ready with { Speed = double.NaN }));
        Assert.Equal(["speed"], Unmet(Ready with { Speed = -1 }));
    }
}
