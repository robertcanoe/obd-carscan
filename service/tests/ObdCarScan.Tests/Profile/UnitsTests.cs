using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Tests.Profile;

public sealed class UnitsTests
{
    [Theory]
    [InlineData("degC", "°C")]
    [InlineData("Grad C", "°C")]
    [InlineData("m^3/h", "m³/h")]
    [InlineData("mg/Hub", "mg/embolada")]
    [InlineData("Grad KW", "° cigüeñal")]
    [InlineData("1/min", "rpm")]
    [InlineData("hPa", "hPa")]
    [InlineData("desconocida", "desconocida")]
    public void Las_unidades_se_muestran_en_espanol_y_bien_escritas(string source, string shown) =>
        Assert.Equal(shown, Units.Display(source));

    [Theory]
    [InlineData("hex")]
    [InlineData("0/1")]
    [InlineData("0-n")]
    [InlineData("")]
    [InlineData(null)]
    public void Los_marcadores_de_tipo_no_son_unidades(string? source) => Assert.Null(Units.Display(source));
}
