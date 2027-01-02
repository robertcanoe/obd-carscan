using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;

namespace ObdCarScan.Tests.Engine;

/// <summary>El controlador del adaptador OBD contra uno simulado, con el Škoda inventado detrás.</summary>
public sealed class AdapterBusTests : IDisposable
{
    private const byte Engine = ObdRequests.EngineAddress;
    private const byte Body = 0x09;

    private readonly SimulatedAdapter _adapter = new(SimulatedCar.CreateDemo(CarModel.Rapid)) { Listens = TimeSpan.FromMilliseconds(15) };
    private AdapterBus? _bus;

    private AdapterBus Bus => _bus ??= AdapterBus.OpenVirtual(_adapter.Open, CarModel.Rapid);

    public void Dispose() => _bus?.Dispose();

    private Exchange Read(byte address, byte[] request) => Bus.Send(address, request, ExchangeOptions.Read);

    private Exchange Once(byte address, byte[] request) => Bus.Send(address, request, ExchangeOptions.Unattended);

    /// <summary>Lo que ha llegado al coche, en hexadecimal.</summary>
    private List<string> Arrived => [.. _adapter.Requests.Select(r => Convert.ToHexString(r.Data))];

    /// <summary>Una de cada lectura que sabe hacer la aplicación.</summary>
    public static TheoryData<byte, string> Reads => new()
    {
        { Engine, "0100" }, { Engine, "010C0D05" }, { Engine, "01040506070B0C" }, { Engine, "020C00" }, { Engine, "03" }, { Engine, "07" },
        { Engine, "0A" }, { Engine, "0902" }, { Engine, "0904" }, { Body, "22F187" }, { Body, "22F189" }, { Body, "22F197" },
        { Body, "19022D" }, { Body, "19069A1A15FF" },
    };

    [Theory]
    [MemberData(nameof(Reads))]
    public void Lee_respuestas_cortas_y_largas(byte address, string request)
    {
        var data = Convert.FromHexString(request);

        var exchange = Read(address, data);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.False(exchange.Resent);
        Assert.True(Answers.IsAnswerTo(data, exchange.Response));
        Assert.Equal([request], Arrived);
    }

    [Fact]
    public void Junta_una_respuesta_de_muchas_tramas()
    {
        var body = _adapter.Car.Ecu(Body);
        for (var i = 0; i < 60; i++)
        {
            body.Faults.Add(new SimulatedFault(0x800000 + (i * 0x101), 0x28));
        }

        var exchange = Read(Body, ObdRequests.ModuleFaults);

        // 61 averías son 247 bytes en 36 tramas: el turno de cada una da la vuelta dos veces.
        Assert.Equal(body.Respond(ObdRequests.ModuleFaults), exchange.Response);
        Assert.Equal(61, FaultList.DecodeUdsFaults(exchange.Response!, DiagnosticProtocol.Vag).Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Le_da_igual_que_el_adaptador_ensene_el_relleno_o_se_quede_la_letra_que_lo_interrumpe(bool padding, bool keeps)
    {
        _adapter.ShowsPadding = padding;
        _adapter.KeepsInterruption = keeps;

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Values([0x0C])).Status);
            Assert.Equal(ExchangeStatus.Ok, Read(Body, ObdRequests.PartNumber).Status);
            Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Vin).Status);
        }

        Assert.Equal(15, Arrived.Count);
    }

    [Fact]
    public void Un_rechazo_es_una_respuesta()
    {
        var exchange = Read(Engine, ObdRequests.Values([0x5C]));

        Assert.Equal((ExchangeStatus.Rejected, (byte?)0x12), (exchange.Status, exchange.NegativeResponseCode));
        Assert.Single(Arrived);
    }

    [Fact]
    public void Si_la_centralita_pide_tiempo_se_sigue_escuchando_sin_repetir()
    {
        _adapter.PendingDelay = TimeSpan.FromMilliseconds(200);
        _adapter.Listens = TimeSpan.FromMilliseconds(400);
        _adapter.Behaviour = (_, _) => Misbehaviour.Pending;

        var exchange = Read(Body, ObdRequests.ModuleFaults);

        Assert.Equal(ExchangeStatus.Ok, exchange.Status);
        Assert.Single(Arrived);
    }

    [Fact]
    public void Si_pide_tiempo_y_no_contesta_no_se_confunde_con_un_rechazo()
    {
        _adapter.Script = (_, request, _) => [$"778 03 7F {request[0]:X2} 78\r"];

        var exchange = Once(Body, ObdRequests.ModuleFaults);

        Assert.Equal(ExchangeStatus.StillBusy, exchange.Status);
    }

    [Fact]
    public void Una_centralita_que_calla_se_pregunta_dos_veces_o_una_si_asi_se_pide()
    {
        Assert.Equal(ExchangeStatus.NoResponse, Read(0x13, ObdRequests.PartNumber).Status);
        Assert.Equal(2, Arrived.Count);

        _adapter.ClearRequests();
        Assert.Equal(ExchangeStatus.NoResponse, Once(0x13, ObdRequests.PartNumber).Status);
        Assert.Single(Arrived);
    }

    [Fact]
    public void Solo_en_el_USB_es_cosa_del_cable_y_no_del_coche()
    {
        _adapter.InCar = false;

        var exchange = Read(Engine, ObdRequests.Supported(0));

        Assert.Equal(ExchangeStatus.CableError, exchange.Status);
        Assert.Empty(Arrived);
    }

    /// <summary>El fallo que el fabricante reconoce en algunos OBDLink EX se ve así: hay tensión, pero nadie en la red.</summary>
    [Fact]
    public void Con_corriente_y_sin_red_es_el_coche_el_que_no_contesta()
    {
        _adapter.Deaf = true;

        var exchange = Once(Engine, ObdRequests.Supported(0));

        Assert.Equal((ExchangeStatus.NoResponse, AdapterBus.NobodyThere), (exchange.Status, exchange.Error));
    }

    [Fact]
    public void Desenchufado_no_se_queda_esperando()
    {
        Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Supported(0)).Status);
        _adapter.Unplugged = true;

        Assert.Equal(ExchangeStatus.CableError, Read(Engine, ObdRequests.Supported(0)).Status);
    }

    [Theory]
    [InlineData(Misbehaviour.BadChecksum)]
    [InlineData(Misbehaviour.Truncated)]
    public void Una_respuesta_danada_no_vale(Misbehaviour damage)
    {
        _adapter.Behaviour = (_, _) => damage;

        foreach (var (address, request) in new[] { (Engine, ObdRequests.Vin), (Body, ObdRequests.ModuleFaults), (Engine, ObdRequests.Values([0x0C])) })
        {
            var exchange = Once(address, request);
            Assert.Equal(ExchangeStatus.CommError, exchange.Status);
            Assert.Null(exchange.Response);
        }
    }

    [Fact]
    public void Si_falta_una_trama_o_llegan_cambiadas_de_orden_no_vale()
    {
        foreach (var spoil in new Func<IReadOnlyList<string>, IReadOnlyList<string>>[]
        {
            l => [l[0], l[2]], l => [l[0], l[2], l[1]], l => [l[0], l[1], l[1], l[2]], l => [l[1], l[2]], l => [l[0], l[0], l[1], l[2]],
        })
        {
            _adapter.Script = (_, _, lines) => spoil(lines);
            Assert.Equal(ExchangeStatus.CommError, Once(Engine, ObdRequests.Vin).Status);
        }

        _adapter.Script = null;
        Assert.Equal(ExchangeStatus.Ok, Once(Engine, ObdRequests.Vin).Status);
    }

    [Fact]
    public void Una_respuesta_a_otra_pregunta_o_de_otra_centralita_no_se_da_por_buena()
    {
        _adapter.Script = (_, _, _) => ["778 06 62 F1 87 39 58 30\r"];
        Assert.Equal(ExchangeStatus.CommError, Once(Body, ObdRequests.SoftwareVersion).Status);

        _adapter.Script = (_, _, _) => ["7E8 04 41 0C 0B E0\r"];
        Assert.Equal(ExchangeStatus.CommError, Once(Body, ObdRequests.PartNumber).Status);

        // Una rezagada delante de la buena no la estropea.
        _adapter.Script = (_, _, lines) => ["7E8 03 41 0D 00\r", .. lines];
        Assert.Equal(ExchangeStatus.Ok, Once(Engine, ObdRequests.Values([0x0C])).Status);
    }

    [Fact]
    public void Un_adaptador_que_se_reinicia_se_vuelve_a_preparar()
    {
        Assert.Equal(ExchangeStatus.Ok, Read(Body, ObdRequests.PartNumber).Status);
        _adapter.Restart();

        Assert.Equal(ExchangeStatus.Ok, Read(Body, ObdRequests.PartNumber).Status);
        Assert.False(_adapter.Searched);
    }

    /// <summary>
    /// Entre el ordenador y el adaptador no hay suma de comprobación. Aquí se cambia cada bit de cada letra de cada lectura: al coche solo
    /// llega la de verdad.
    /// </summary>
    [Theory]
    [MemberData(nameof(Reads))]
    public void Un_bit_cambiado_por_el_camino_no_llega_al_coche(byte address, string request)
    {
        // Primero, apuntar a esa centralita: así lo que se estropea es la petición.
        Assert.Equal(ExchangeStatus.Ok, Read(address, Convert.FromHexString(request)).Status);
        for (var position = 0; position < request.Length; position++)
        {
            for (var bit = 0; bit < 8; bit++)
            {
                _adapter.ClearRequests();
                var heard = 0;
                _adapter.Mishears = letter => heard++ == position ? (char)(letter ^ (1 << bit)) : letter;

                var exchange = Read(address, Convert.FromHexString(request));

                Assert.Equal((ExchangeStatus.Ok, true), (exchange.Status, exchange.Resent));
                Assert.Equal([request], Arrived);
                Assert.Equal(0, _adapter.Repeated);
            }
        }
    }

    /// <summary>Lo mismo con las órdenes que dicen a quién se pregunta: una mal oída mandaría la lectura a otra centralita.</summary>
    [Fact]
    public void Un_bit_cambiado_en_una_orden_no_cambia_la_centralita_ni_llega_al_coche()
    {
        // ATSH70E, ATFCSH70E y ATCRA778, sin los retornos de carro: esos van en la prueba siguiente.
        int[] returns = ["ATSH70E".Length, "ATSH70E\rATFCSH70E".Length];
        for (var position = 0; position < "ATSH70E\rATFCSH70E\rATCRA778".Length; position++)
        {
            for (var bit = 0; bit < 8 && !returns.Contains(position); bit++)
            {
                _adapter.Mishears = null;
                Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Supported(0)).Status);
                _adapter.ClearRequests();
                var heard = 0;
                _adapter.Mishears = letter => heard++ == position ? (char)(letter ^ (1 << bit)) : letter;

                var exchange = Read(Body, ObdRequests.PartNumber);

                Assert.Equal(ExchangeStatus.Ok, exchange.Status);
                Assert.All(_adapter.Requests, r => Assert.Equal((Body, "22F187"), (r.Target, Convert.ToHexString(r.Data))));
            }
        }
    }

    /// <summary>Sin su retorno de carro, el adaptador guarda la línea sin hacer nada. Ni se pierde la conexión ni se manda dos veces.</summary>
    [Theory]
    [InlineData("ATSH70E")]
    [InlineData("ATSH70E\rATFCSH70E")]
    [InlineData("ATSH70E\rATFCSH70E\rATCRA778\r22F187")]
    public void Si_se_pierde_un_retorno_de_carro_se_vuelve_a_intentar(string before)
    {
        Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Supported(0)).Status);
        _adapter.ClearRequests();
        var heard = 0;
        _adapter.Mishears = letter => heard++ == before.Length ? '\f' : letter;

        Assert.Equal(ExchangeStatus.Ok, Read(Body, ObdRequests.PartNumber).Status);

        Assert.Equal(["22F187"], Arrived);
    }

    [Fact]
    public void Lo_que_dejo_a_medias_otro_programa_no_llega_al_coche()
    {
        // Sin retorno de carro, el adaptador guarda la línea: el siguiente la mandaría.
        _adapter.LeaveHalfWritten("14FFFFFF");

        Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Supported(0)).Status);

        Assert.Equal(["0100"], Arrived);
    }

    /// <summary>
    /// La última puerta: se prueban los 256 servicios, con y sin datos, y solo pasan las lecturas conocidas. De las demás no le llega al
    /// adaptador ni una letra.
    /// </summary>
    [Fact]
    public void Ninguna_otra_peticion_llega_al_adaptador()
    {
        Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Supported(0)).Status);
        _adapter.ClearRequests();
        var heard = 0;
        _adapter.Mishears = letter =>
        {
            heard++;
            return letter;
        };
        for (var service = 0; service < 256; service++)
        {
            byte[][] requests =
            [
                [(byte)service, 0xFF, 0xFF, 0xFF], [(byte)service, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07], [(byte)service, 0xF1, 0x90],
            ];
            foreach (var request in service is 0x01 or 0x03 or 0x07 or 0x0A ? requests[1..2] : [.. requests, [(byte)service]])
            {
                Assert.Throws<WriteBlockedException>(() => Read(Engine, request));
            }
        }

        foreach (var write in new byte[][]
        {
            [0x04], [0x14, 0xFF, 0xFF, 0xFF], [0x2E, 0xF1, 0x90], [0x2F, 0x01, 0x02, 0x03], [0x31, 0x01, 0xFF, 0x00], [0x11, 0x01],
            [0x27, 0x01], [0x10, 0x03], [0x10, 0x02], [0x28, 0x03], [0x85, 0x02], [0x08, 0x01], [0x3E, 0x00],
        })
        {
            Assert.Throws<WriteBlockedException>(() => Read(Body, write));
        }

        Assert.Throws<WriteBlockedException>(() => Bus.SendFunctional(ObdRequests.Supported(0), ExchangeOptions.Functional));
        // Una lectura, pero a una dirección que no es de este coche.
        Assert.Throws<WriteBlockedException>(() => Read(0x12, ObdRequests.PartNumber));
        Assert.Equal(0, heard);
        Assert.Empty(Arrived);
    }

    [Fact]
    public void Al_adaptador_solo_se_le_dan_las_ordenes_de_siempre()
    {
        foreach (var module in CarModel.Rapid.Modules)
        {
            Once(module.Address, ObdRequests.PartNumber);
        }

        string[] known =
        [
            "ATZ", "ATL0", "ATS1", "ATH1", "ATCAF1", "ATCFC1", "ATSP6", "ATAT1", "ATSTFF", "STI", "STDI", "STSN", "ATFCSD300000", "ATFCSM1",
        ];
        var others = _adapter.Commands.Except(known).ToList();
        Assert.All(others, c => Assert.Matches("^(ATSH7|ATFCSH7|ATCRA7)[0-9A-F]{2}$", c));
        // Ni un retorno de carro suelto, que repetiría la petición anterior, ni una búsqueda de protocolo, que manda las suyas.
        Assert.Equal((0, false), (_adapter.Repeated, _adapter.Searched));
    }

    [Fact]
    public void Dice_con_que_adaptador_habla()
    {
        Assert.Equal(new AdapterIdentity("STN2232 v5.12.4", "OBDLink EX r2.7.1", "000000000001"), Bus.Identity);
    }

    [Fact]
    public void Sirve_un_ELM327_que_tenga_las_mismas_ordenes_aunque_vaya_mas_despacio()
    {
        _adapter.Speed = 38_400;
        _adapter.Device = null;
        _adapter.Serial = null;

        Assert.Equal(new AdapterIdentity("ELM327 v1.4b", null, null), Bus.Identity);
        Assert.Equal(ExchangeStatus.Ok, Read(Engine, ObdRequests.Vin).Status);
    }

    [Theory]
    [InlineData("ATCRA")]
    [InlineData("ATFCSM1")]
    [InlineData("ATFCSH")]
    public void A_un_adaptador_al_que_le_falta_una_orden_no_se_le_pide_nada(string missing)
    {
        _adapter.Missing.Add(missing);

        var exchange = Read(Body, ObdRequests.PartNumber);

        Assert.Equal(ExchangeStatus.CableError, exchange.Status);
        Assert.Contains(missing, exchange.Error!, StringComparison.Ordinal);
        Assert.Empty(Arrived);
    }

    [Fact]
    public void Lo_que_no_es_un_adaptador_se_dice()
    {
        // Un cable K+DCAN devuelve lo que se le escribe y nada más.
        var problem = Assert.Throws<NotAnAdapterException>(() => AdapterBus.OpenVirtual(_ => new EchoPort(), CarModel.Rapid));
        Assert.Contains("K+DCAN", problem.Message, StringComparison.Ordinal);

        _adapter.Missing.Add("ATH1");
        problem = Assert.Throws<NotAnAdapterException>(() => AdapterBus.OpenVirtual(_adapter.Open, CarModel.Rapid));
        Assert.Contains("ATH1", problem.Message, StringComparison.Ordinal);
    }

    private sealed class EchoPort : IAdapterPort
    {
        private readonly Queue<byte> _echo = new();

        public void Write(ReadOnlySpan<byte> data)
        {
            foreach (var b in data)
            {
                _echo.Enqueue(b);
            }
        }

        public int Read(Span<byte> buffer, int timeoutMs)
        {
            var count = 0;
            while (count < buffer.Length && _echo.TryDequeue(out var b))
            {
                buffer[count++] = b;
            }

            return count;
        }

        public void Dispose()
        {
        }
    }
}
