using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Service.Session;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>Qué pregunta la aplicación por su cuenta: lo justo, solo a la DDE, y nada a un coche que duerme.</summary>
public sealed class QuietCarTests : IDisposable
{
    private readonly SessionHarness _car = new();

    public void Dispose() => _car.Clean();

    [Fact]
    public void Al_conectar_solo_se_pregunta_a_la_electronica_del_motor()
    {
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromMinutes(1));

        Assert.Equal(ConnectionState.Connected, _car.Session.Snapshot.State);
        Assert.All(_car.Asked, a => Assert.Equal(0x12, a.Address));
        Assert.Single(_car.Asked, a => a.Request is [0x1A, 0x80]);
        // Después, solo la tensión y la velocidad.
        Assert.All(_car.Asked.Skip(1), a => Assert.Equal([0x2C, 0x10], a.Request[..2]));
    }

    /// <summary>Regresión: con el contacto quitado y una pestaña abierta salían unas 1.900 peticiones por hora.</summary>
    [Fact]
    public void Con_el_contacto_quitado_cada_vez_se_pregunta_menos_y_despues_nada()
    {
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromSeconds(30));
        _car.Outcome = (_, _) => ExchangeStatus.NoResponse;
        var before = _car.Asked.Count;
        var start = _car.Time.GetUtcNow();

        _car.Pass(TimeSpan.FromHours(1));

        var asked = _car.Asked.Skip(before).ToList();
        Assert.InRange(asked.Count, 4, 13);
        Assert.True(asked[^1].At - start < TimeSpan.FromMinutes(6), $"La última, a los {asked[^1].At - start}");
        Assert.All(asked, a => Assert.Equal(0x12, a.Address));
        var snapshot = _car.Session.Snapshot;
        Assert.Equal(ConnectionState.CarSilent, snapshot.State);
        Assert.True(snapshot.Paused);
        Assert.Null(snapshot.NextRetryAt);
        Assert.Contains("ha dejado de preguntarle", snapshot.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void El_usuario_puede_volver_a_buscar_el_coche()
    {
        _car.Outcome = (_, _) => ExchangeStatus.NoResponse;
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromMinutes(10));
        Assert.True(_car.Session.Snapshot.Paused);

        _car.Outcome = (_, _) => ExchangeStatus.Ok;
        _car.Session.Connect(SessionHarness.Port);

        Assert.Equal(ConnectionState.Connected, _car.Session.Snapshot.State);
        Assert.False(_car.Session.Snapshot.Paused);
        Assert.Null(_car.Session.Snapshot.Problem);
    }

    [Fact]
    public void Si_se_pone_el_contacto_mientras_aun_se_busca_se_conecta_solo()
    {
        _car.Outcome = (_, _) => ExchangeStatus.NoResponse;
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromMinutes(1));
        Assert.Equal(ConnectionState.CarSilent, _car.Session.Snapshot.State);

        _car.Outcome = (_, _) => ExchangeStatus.Ok;
        _car.Pass(TimeSpan.FromMinutes(1));

        Assert.Equal(ConnectionState.Connected, _car.Session.Snapshot.State);
    }

    [Fact]
    public void Sin_ninguna_ventana_abierta_no_se_pregunta_nada()
    {
        _car.Session.Connect(SessionHarness.Port);
        _car.Watching = false;
        var before = _car.Asked.Count;

        _car.Pass(TimeSpan.FromMinutes(10));

        Assert.Equal(before, _car.Asked.Count);
    }

    /// <summary>
    /// Regresión: tras un mal contacto del cable en marcha se preguntaba a todas las centralitas, también al airbag y a
    /// los frenos.
    /// </summary>
    [Fact]
    public void Al_reconectar_en_marcha_solo_se_habla_con_la_electronica_del_motor()
    {
        _car.Car.Ecu(0x12).LiveRaw[0x000D] = [0x78]; // 120 km/h
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromSeconds(10));
        Assert.Equal(Motion.Moving, _car.Session.Motion);
        var before = _car.Asked.Count;

        _car.Plugged = false;
        _car.Pass(TimeSpan.FromSeconds(3));
        Assert.Equal(ConnectionState.NoCable, _car.Session.Snapshot.State);
        _car.Plugged = true;
        _car.Pass(TimeSpan.FromSeconds(20));

        Assert.Equal(ConnectionState.Connected, _car.Session.Snapshot.State);
        Assert.True(_car.Asked.Count > before);
        Assert.All(_car.Asked, a => Assert.Equal(0x12, a.Address));
    }

    [Fact]
    public void Lo_que_se_sabe_del_movimiento_caduca()
    {
        _car.Session.Connect(SessionHarness.Port);
        Assert.Equal(Motion.Unknown, _car.Session.Motion);

        _car.Pass(TimeSpan.FromSeconds(3));
        Assert.Equal(Motion.Stationary, _car.Session.Motion);

        // La DDE deja de contestar: al poco ya no consta que esté parado.
        _car.Outcome = (_, _) => ExchangeStatus.NoResponse;
        _car.Pass(TimeSpan.FromSeconds(20));
        Assert.Equal(Motion.Unknown, _car.Session.Motion);
    }

    /// <summary>
    /// Regresión: si el reloj del ordenador se atrasaba una hora (al sincronizarse), durante esa hora no se volvía a
    /// preguntar nada y seguía constando que el coche estaba parado.
    /// </summary>
    [Fact]
    public void Un_reloj_que_se_atrasa_no_alarga_lo_que_se_sabe()
    {
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromSeconds(3));
        Assert.Equal(Motion.Stationary, _car.Session.Motion);
        var asked = _car.Asked.Count;

        _car.Time.Advance(TimeSpan.FromHours(-1));

        Assert.Equal(Motion.Unknown, _car.Session.Motion);
        _car.Pass(TimeSpan.FromSeconds(3));
        Assert.True(_car.Asked.Count > asked);
        Assert.Equal(Motion.Stationary, _car.Session.Motion);
        // Es el mismo coche: no hace falta volver a identificarlo.
        Assert.Equal([0x2C, 0x10], _car.Asked[asked].Request[..2]);
    }

    /// <summary>Regresión: con el cable en el USB y fuera del coche se decía «Cable desconectado».</summary>
    [Fact]
    public void El_cable_en_el_USB_sin_coche_no_es_un_cable_desenchufado()
    {
        _car.Outcome = (_, _) => ExchangeStatus.CableError;
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromSeconds(20));

        var snapshot = _car.Session.Snapshot;
        Assert.Equal(ConnectionState.CableReady, snapshot.State);
        Assert.Contains("está en el USB", snapshot.Problem, StringComparison.Ordinal);
        // Los reintentos no llenan el registro.
        Assert.Single(_car.Log.RecentAudit(100), a => a.Kind == "conexión perdida");

        _car.Outcome = (_, _) => ExchangeStatus.Ok;
        _car.Pass(TimeSpan.FromSeconds(20));
        Assert.Equal(ConnectionState.Connected, _car.Session.Snapshot.State);

        _car.Plugged = false;
        _car.Pass(TimeSpan.FromSeconds(1));
        Assert.Equal(ConnectionState.NoCable, _car.Session.Snapshot.State);
        Assert.Equal("Cable desconectado.", _car.Session.Snapshot.Problem);
    }

    [Theory]
    [InlineData(0x78, 0x76)] // 11,999 V
    [InlineData(0x71, 0x5F)] // 11,29 V
    [InlineData(0x78, 0x79)] // 12,000 V
    [InlineData(0x7D, 0x6D)] // 12,49 V
    public void Por_debajo_de_12_voltios_se_avisa(int high, int low)
    {
        var volts = ((high << 8) | low) * 0.389105 / 1000;
        _car.Car.Ecu(0x12).LiveRaw[0x012C] = [(byte)high, (byte)low];

        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromSeconds(3));

        Assert.Equal(volts, _car.Session.Snapshot.Voltage!.Value, 3);
        Assert.Equal(volts < 12.0, _car.Session.Snapshot.LowVoltage);
    }

    /// <summary>Con las ventanas cerradas no se nota que el cable ha cambiado de coche: al volver se pregunta cuál es.</summary>
    [Fact]
    public void Tras_un_rato_sin_hablar_podria_ser_otro_coche()
    {
        _car.Session.Connect(SessionHarness.Port);
        _car.Pass(TimeSpan.FromSeconds(5));
        _car.Session.Remember(0x72, null, "frm_87");
        _car.Session.Recognize(new ObdCarScan.Service.Storage.VehicleRecord(
            1, null, _car.Time.GetUtcNow(), ObdCarScan.Diagnostics.Vehicle.CarModel.E90));

        _car.Watching = false;
        _car.Pass(TimeSpan.FromMinutes(2));
        _car.Watching = true;
        _car.Pass(TimeSpan.FromSeconds(1));

        Assert.Null(_car.Session.Vehicle);
        Assert.Null(_car.Session.SgbdAt(0x72));
        Assert.Equal("d71n47c0", _car.Session.SgbdAt(0x12));
        Assert.Equal([0x1A, 0x80], _car.Asked[^1].Request);
        _car.Pass(TimeSpan.FromSeconds(3));
        Assert.Equal(Motion.Stationary, _car.Session.Motion);
    }

    [Fact]
    public void Otro_coche_no_hereda_las_variantes_del_anterior()
    {
        _car.Session.Connect(SessionHarness.Port);
        Assert.Equal("d71n47c0", _car.Session.SgbdAt(0x12));
        _car.Session.Remember(0x72, null, "frm_87");

        _car.Car.Ecu(0x12).Identification = [0x5A, 0x80];
        _car.Session.Connect(SessionHarness.Port);

        Assert.Null(_car.Session.SgbdAt(0x12));
        Assert.Null(_car.Session.SgbdAt(0x72));
    }
}
