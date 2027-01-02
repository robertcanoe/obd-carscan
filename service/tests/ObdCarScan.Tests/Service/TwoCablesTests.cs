using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Service.Session;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Con dos clases de cable: a cada coche se le busca el suyo, y se dice cuál falta.</summary>
public sealed class TwoCablesTests : IDisposable
{
    private readonly SessionHarness _car = new();
    private readonly FakePorts _ports = new();
    private readonly List<string> _opened = [];

    public void Dispose() => _car.Clean();

    private SerialCableFactory Factory(Exception? failure = null) => new(_ports, _car.Settings, (model, port) =>
    {
        _opened.Add($"{model.Id} {port}");
        throw failure ?? new BusOpenException("no importa");
    });

    private void Plug(params string[] ports)
    {
        _ports.Plugged.Clear();
        _ports.Plugged.AddRange(ports);
    }

    private string Refusal(CarModel model, string? requested = null) =>
        Assert.Throws<NoCableException>(() => Factory().Choose(model, requested, null)).Message;

    [Fact]
    public void Con_los_dos_enchufados_cada_coche_usa_el_suyo()
    {
        Plug(FakePorts.ObdLink, FakePorts.Kdcan, FakePorts.Arduino);

        Assert.Equal(FakePorts.Kdcan, Factory().Choose(CarModel.E90, null, null));
        Assert.Equal(FakePorts.Kdcan, Factory().Choose(CarModel.F31, null, null));
        Assert.Equal(FakePorts.ObdLink, Factory().Choose(CarModel.Rapid, null, null));
    }

    [Fact]
    public void Si_solo_esta_el_del_otro_se_dice()
    {
        Plug(FakePorts.ObdLink);
        Assert.Contains("hace falta el cable K+DCAN", Refusal(CarModel.E90), StringComparison.Ordinal);
        // Ni aunque se elija a mano: con él no se leen.
        Assert.Contains("hace falta el cable K+DCAN", Refusal(CarModel.F31, FakePorts.ObdLink), StringComparison.Ordinal);

        Plug(FakePorts.Kdcan);
        Assert.Contains("no sirve para este coche", Refusal(CarModel.Rapid), StringComparison.Ordinal);

        Plug();
        Assert.Contains("ningún adaptador", Refusal(CarModel.Rapid), StringComparison.Ordinal);
        Assert.Contains("ningún cable", Refusal(CarModel.E90), StringComparison.Ordinal);
    }

    [Fact]
    public void Un_adaptador_sin_nombre_se_elige_a_mano_y_se_recuerda_aparte_del_cable()
    {
        Plug(FakePorts.Arduino, FakePorts.Kdcan);

        // Un ELM327 no dice lo que es: puede llevar cualquier chip.
        Assert.Equal(FakePorts.Arduino, Factory().Choose(CarModel.Rapid, FakePorts.Arduino, null));

        Assert.Equal(FakePorts.Arduino, Factory().Choose(CarModel.Rapid, null, null));
        Assert.Equal(FakePorts.Kdcan, Factory().Choose(CarModel.E90, null, null));
    }

    [Fact]
    public void Con_dos_OBDLink_hay_que_elegir()
    {
        Plug(FakePorts.ObdLink, FakePorts.AnotherObdLink);

        Assert.Contains("varios adaptadores", Refusal(CarModel.Rapid), StringComparison.Ordinal);
    }

    [Fact]
    public void Cada_coche_abre_el_puerto_con_lo_suyo_y_el_motivo_de_un_fallo_no_se_pierde()
    {
        var closed = Assert.Throws<BusOpenException>(() => Factory().Open(CarModel.Rapid, FakePorts.ObdLink));
        Assert.Equal("No se pudo abrir (prueba).", closed.Message);

        // El puerto se abre, pero no hay un adaptador: eso es lo que hay que contar.
        var wrong = Assert.Throws<NotAnAdapterException>(() => Factory(new NotAnAdapterException("No es un adaptador.")).Open(CarModel.Rapid, FakePorts.Kdcan));
        Assert.Equal("No es un adaptador.", wrong.Message);
        Assert.Equal([$"rapid {FakePorts.ObdLink}", $"rapid {FakePorts.Kdcan}"], _opened);
    }
}
