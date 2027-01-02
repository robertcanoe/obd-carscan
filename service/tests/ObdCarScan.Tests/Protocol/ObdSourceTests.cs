using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Tests.Protocol;

/// <summary>Qué se le pregunta a un coche con adaptador OBD y qué se entiende, también cuando no contesta como el simulado.</summary>
public sealed class ObdSourceTests : IEcuBus, IExchangeLog, IMotionInterlock
{
    private const byte Engine = ObdRequests.EngineAddress;

    private readonly List<string> _asked = [];
    private readonly SimulatedCar _car = SimulatedCar.CreateDemo(CarModel.Rapid);
    private readonly ObdSource _source;
    private VariantData? _engine;

    public ObdSourceTests()
    {
        _source = new ObdSource(new GuardedBus(
            this, ObdPolicy.For(CarModel.Rapid), a => a == Engine ? _engine : null, this, this, WriteLock.Closed));
    }

    /// <summary>Lo que contesta en lugar del simulado: null para lo de siempre, vacío para callar.</summary>
    private Func<byte, byte[], byte[]?> Instead { get; set; } = (_, _) => null;

    bool IEcuBus.IsOpen => true;

    string? IMotionInterlock.MotionProblem => null;

    void IExchangeLog.Exchanged(Exchange exchange, Addressing addressing)
    {
    }

    void IExchangeLog.Denied(byte address, ReadOnlyMemory<byte> request, string reason) => Assert.Fail(reason);

    void IDisposable.Dispose()
    {
    }

    Exchange IEcuBus.Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        var copy = request.ToArray();
        WriteLock.CheckObd(copy);
        _asked.Add($"{address:X2} {Convert.ToHexString(copy)}");
        var answer = Instead(address, copy) ?? _car.Ecus.FirstOrDefault(e => e.Address == address)?.Respond(copy) ?? [];
        return new Exchange
        {
            Address = address, Request = copy, StartedAt = default, Duration = default, Response = answer.Length == 0 ? null : answer,
            Status = answer switch { [] => ExchangeStatus.NoResponse, [0x7F, ..] => ExchangeStatus.Rejected, _ => ExchangeStatus.Ok },
            NegativeResponseCode = answer is [0x7F, _, var code, ..] ? code : null,
        };
    }

    IReadOnlyList<Exchange> IEcuBus.SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options) =>
        throw new InvalidOperationException("A un coche con adaptador OBD no se le pregunta nada a todas a la vez.");

    private void Identify()
    {
        var identity = _source.Identify(Engine, once: true);
        Assert.True(identity.IsOk, identity.Problem);
        _engine = ObdTables.Instance.Variant(ObdTables.EngineVariant, identity.Value);
        _asked.Clear();
    }

    private IReadOnlyList<ParameterDefinition> Parameters(params string[] names) => [.. names.Select(n => _engine!.Parameter(n)!)];

    [Fact]
    public void Al_conectar_solo_se_pregunta_que_valores_tiene_el_motor()
    {
        var identity = _source.Identify(Engine, once: true);

        Assert.Equal(["01 0100", "01 0120", "01 0140"], _asked);
        Assert.DoesNotContain("20", Convert.FromHexString(identity.Value!.Values!).Select(b => b.ToString("X2")));
        Assert.Contains((byte)0x0C, Convert.FromHexString(identity.Value.Values!));
    }

    [Fact]
    public void Al_escanear_ademas_dice_su_pieza_su_programa_y_su_nombre()
    {
        var identity = _source.Identify(Engine);

        Assert.Equal(["01 0100", "01 0120", "01 0140", "01 22F187", "01 22F189", "01 22F197"], _asked);
        Assert.Equal(("9X0907010A", "Motor demo"), (identity.Value!.PartNumber, identity.Value.Name));
        Assert.Equal(["0011"], identity.Value.SoftwareVersions);
    }

    [Fact]
    public void Una_centralita_que_se_niega_a_dar_su_pieza_esta_y_se_lee()
    {
        Instead = (address, request) => address == 0x15 && request[0] == 0x22 ? [0x7F, 0x22, 0x31] : null;

        var identity = _source.Identify(0x15);

        Assert.True(identity.IsOk);
        Assert.Null(identity.Value!.PartNumber);
        Assert.Empty(identity.Value.SoftwareVersions);
        Assert.Equal(ResultStatus.NoResponse, _source.Identify(0x13, once: true).Status);
    }

    [Fact]
    public void Los_valores_se_piden_de_seis_en_seis()
    {
        Identify();

        var values = _source.ReadEngineValues(
            Parameters("PID_0C", "PID_0D", "PID_04", "PID_05", "PID_06", "PID_07", "PID_0B", "PID_34_AB", "PID_34_CD"), define: false);

        Assert.Equal(["01 010C0D04050607", "01 010B34"], _asked);
        Assert.Equal(9, values.Value!.Count);
        // Dos medidas del mismo identificador, en el orden en que se pidieron.
        Assert.Equal(["PID_34_AB", "PID_34_CD"], values.Value.TakeLast(2).Select(v => v.Parameter.Name));
    }

    [Fact]
    public void Si_el_motor_no_admite_varios_a_la_vez_se_piden_uno_a_uno_y_no_se_vuelve_a_intentar()
    {
        Identify();
        Instead = (_, request) => request is [0x01, _, _, ..] ? [0x7F, 0x01, 0x12] : null;
        var wanted = Parameters("PID_0C", "PID_0D", "PID_05");

        Assert.Equal(3, _source.ReadEngineValues(wanted, define: false).Value!.Count);
        Assert.Equal(["01 010C0D05", "01 010C", "01 010D", "01 0105"], _asked);

        _asked.Clear();
        Assert.Equal(3, _source.ReadEngineValues(wanted, define: false).Value!.Count);
        Assert.Equal(["01 010C", "01 010D", "01 0105"], _asked);
    }

    [Fact]
    public void Si_contesta_solo_a_algunos_se_dan_esos()
    {
        Identify();
        // La norma se lo permite: los que no tiene, los calla.
        Instead = (_, request) => request is [0x01, 0x0C, 0x0D, 0x05] ? [0x41, 0x0C, 0x0B, 0xE0, 0x05, 0x82] : null;

        var values = _source.ReadEngineValues(Parameters("PID_0C", "PID_0D", "PID_05"), define: false);

        Assert.Equal(["PID_0C", "PID_05"], values.Value!.Select(v => v.Parameter.Name));
        Assert.Equal([760.0, 90.0], values.Value!.Select(v => v.Value));
    }

    [Fact]
    public void Si_mezcla_algo_que_no_se_le_ha_pedido_no_se_adivina()
    {
        Identify();
        // Un identificador de más corre todos los siguientes: se piden otra vez por separado.
        Instead = (_, request) => request is [0x01, 0x0C, 0x0D] ? [0x41, 0x0C, 0x0B, 0xE0, 0x99, 0x01, 0x0D, 0x00] : null;

        var values = _source.ReadEngineValues(Parameters("PID_0C", "PID_0D"), define: false);

        Assert.Equal(["01 010C0D", "01 010C", "01 010D"], _asked);
        Assert.Equal([760.0, 0.0], values.Value!.Select(v => Math.Round(v.Value / 40) * 40));
    }

    [Fact]
    public void Si_el_motor_calla_no_se_pregunta_lo_demas()
    {
        Identify();
        Instead = (_, _) => [];

        var values = _source.ReadEngineValues(
            Parameters("PID_0C", "PID_0D", "PID_04", "PID_05", "PID_06", "PID_07", "PID_0B"), define: false, once: true);

        Assert.Equal(ResultStatus.NoResponse, values.Status);
        Assert.Single(_asked);
    }

    [Fact]
    public void Las_tres_listas_de_averias_se_juntan_en_una()
    {
        var faults = _source.ReadFaults(Engine);

        Assert.Equal(["01 03", "01 07", "01 0A"], _asked);
        Assert.Equal([(0x0171, (byte)0x0E), (0x0302, (byte)0x04)], faults.Value!.Select(f => (f.Code, f.Status.Raw)));
        Assert.True(faults.Value![0].Status.Permanent);
        Assert.Null(faults.Problem);
    }

    [Fact]
    public void Sin_la_lista_de_confirmadas_no_se_dice_que_no_haya_averias_y_sin_la_de_pendientes_se_avisa()
    {
        Instead = (_, request) => request is [0x03] ? [] : null;
        Assert.Equal(ResultStatus.NoResponse, _source.ReadFaults(Engine).Status);
        Assert.Null(_source.ReadFaults(Engine).Value);

        Instead = (_, request) => request is [0x07] or [0x0A] ? [0x7F, request[0], 0x11] : null;
        var faults = _source.ReadFaults(Engine);
        Assert.Equal([0x0171], faults.Value!.Select(f => f.Code));
        Assert.Contains("pendientes", faults.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Los_datos_del_momento_solo_se_dan_a_la_averia_a_la_que_pertenecen()
    {
        var detail = _source.ReadFaultDetail(Engine, 0x0171, null).Value!;
        Assert.Equal(83, detail.Records[0].Values.Single(v => v.SourceName == "Velocidad").Value);
        Assert.Null(detail.Records[0].MileageKm);

        var other = _source.ReadFaultDetail(Engine, 0x0302, null);
        Assert.Null(other.Value);
        Assert.Contains("son de P0171", other.Problem, StringComparison.Ordinal);

        // Un motor que no guarda nada lo dice con un cero, con un rechazo o callando.
        foreach (var nothing in new byte[][] { [0x42, 0x02, 0x00, 0x00, 0x00], [0x7F, 0x02, 0x12], [] })
        {
            Instead = (_, request) => request[0] == 0x02 ? nothing : null;
            var none = _source.ReadFaultDetail(Engine, 0x0171, null);
            Assert.Equal((ResultStatus.Ok, (FaultDetail?)null), (none.Status, none.Value));
            Assert.Contains("no ha guardado", none.Problem, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void El_bastidor_tiene_que_ser_un_bastidor()
    {
        Assert.Equal(SimulatedCar.DemoRapidVin, _source.ReadVin().Value);

        foreach (var wrong in new byte[][] { [0x49, 0x02, 0x01, 0x54, 0x4D, 0x42], [0x49, 0x02, 0x01, .. new byte[17]] })
        {
            Instead = (_, _) => wrong;
            Assert.Equal(ResultStatus.CommError, _source.ReadVin().Status);
        }
    }

    [Fact]
    public void Con_el_coche_dormido_no_se_insiste_con_las_demas_centralitas()
    {
        Instead = (_, _) => [];
        var scanner = new Scanner(_source, CarModel.Rapid, ObdTables.Instance);

        Assert.All(scanner.Run(_ => []).ToList(), _ => { });

        Assert.False(scanner.Result!.Complete);
        Assert.Empty(scanner.Result.Modules);
        // El motor, y la pasarela por si solo callara él.
        Assert.Equal(["01 0100", "19 22F187"], _asked);
    }

    [Fact]
    public void Si_solo_calla_el_motor_se_leen_las_demas()
    {
        Instead = (address, _) => address == Engine ? [] : null;
        var scanner = new Scanner(_source, CarModel.Rapid, ObdTables.Instance);

        Assert.NotEmpty(scanner.Run(_ => []).ToList());

        Assert.True(scanner.Result!.Complete);
        Assert.Equal(ResultStatus.NoResponse, scanner.Result.Modules.Single(m => m.Address == Engine).Status);
        Assert.Equal(9, scanner.Result.Modules.Count(m => m.Status == ResultStatus.Ok));
        Assert.Null(scanner.Result.Vin);
    }

    [Fact]
    public void Si_el_bastidor_es_de_otro_coche_el_escaneo_no_guarda_nada()
    {
        _car.Ecu(Engine).Vin = "VSSQIONHQPRUEBA07";
        var scanner = new Scanner(_source, CarModel.Rapid, ObdTables.Instance);

        Assert.NotEmpty(scanner.Run(_ => []).ToList());

        Assert.Equal((false, 0, null), (scanner.Result!.Complete, scanner.Result.Modules.Count, scanner.Result.Vin));
        Assert.Contains("no es un Škoda Rapid", scanner.Result.Problem, StringComparison.Ordinal);
        Assert.DoesNotContain(_asked, a => !a.StartsWith("01 ", StringComparison.Ordinal));
    }

    [Fact]
    public void El_escaneo_lee_el_kilometraje_solo_si_el_motor_lo_tiene()
    {
        var scanner = new Scanner(_source, CarModel.Rapid, ObdTables.Instance);
        Assert.NotEmpty(scanner.Run(_ => []).ToList());

        Assert.Null(scanner.Result!.OdometerKm);
        Assert.DoesNotContain(_asked, a => a.StartsWith("01 01A6", StringComparison.Ordinal));
        Assert.Null(scanner.Result.Filter);
    }
}
