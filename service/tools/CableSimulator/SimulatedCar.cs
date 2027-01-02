using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.CableSimulator;

/// <summary>Las centralitas de un coche simulado.</summary>
public sealed class SimulatedCar
{
    private SimulatedCar(CarModel model, IEnumerable<SimulatedEcu> ecus)
    {
        Model = model;
        Ecus = [.. ecus.OrderBy(e => e.Address)];
    }

    /// <summary>Un serie E con esas centralitas.</summary>
    public SimulatedCar(IEnumerable<SimulatedEcu> ecus)
        : this(CarModel.E90, ecus)
    {
    }

    public CarModel Model { get; }

    public IReadOnlyList<SimulatedEcu> Ecus { get; }

    /// <summary>Con el motor parado (y el contacto puesto) se pueden probar las escrituras.</summary>
    public bool EngineRunning
    {
        get => Ecus.All(e => e.EngineRunning);
        set
        {
            foreach (var ecu in Ecus)
            {
                ecu.EngineRunning = value;
            }
        }
    }

    /// <summary>Con el motor parado, los 13 V que exige una escritura solo los da un cargador.</summary>
    public bool ChargerConnected
    {
        get => Ecus.All(e => e.ChargerConnected);
        set
        {
            foreach (var ecu in Ecus)
            {
                ecu.ChargerConnected = value;
            }
        }
    }

    public SimulatedEcu Ecu(byte address) => Ecus.First(e => e.Address == address);

    /// <summary>A quién le llega por un cable K+DCAN: cada generación atiende a su propia dirección general.</summary>
    public IEnumerable<SimulatedEcu> Targets(byte target) =>
        target == (Model.Protocol == DiagnosticProtocol.Uds ? BmwFastFrame.UdsFunctionalAddress : BmwFastFrame.FunctionalAddress)
            ? Ecus
            : Ecus.Where(e => e.Address == target);

    /// <summary>Bastidor claramente falso (contiene I, que ningún bastidor real usa).</summary>
    public const string DemoVin = "VINDEPRUEBA000001";

    /// <summary>El del F31 simulado, igual de falso.</summary>
    public const string DemoTouringVin = "VINDEPRUEBA000002";

    /// <summary>El del Škoda simulado: con la marca y el tipo de un Rapid, que la aplicación comprueba, y tres letras imposibles.</summary>
    public const string DemoRapidVin = "TMBQIONHQPRUEBA03";

    /// <summary>El coche simulado de cada modelo.</summary>
    /// <param name="variants">Perfil con el que sintetizar detalles y datos en vivo.</param>
    public static SimulatedCar CreateDemo(CarModel model, Func<string, VariantData?>? variants = null) =>
        model == CarModel.Rapid ? CreateRapid() : model == CarModel.F31 ? CreateTouring(variants) : CreateSaloon(variants);

    /// <summary>El mismo coche con otra centralita en el sitio de una de las suyas.</summary>
    public SimulatedCar With(SimulatedEcu ecu) => new(Model, Ecus.Where(e => e.Address != ecu.Address).Append(ecu));

    /// <summary>
    /// Un E90 inventado con 16 módulos. Las direcciones, índices y familias son los de la tabla de
    /// asignación de BMW para poder reconocerlos; el resto de datos es inventado. La dirección
    /// <c>92</c> contesta con una identificación vacía, como en el coche grabado.
    /// </summary>
    private static SimulatedCar CreateSaloon(Func<string, VariantData?>? variants)
    {
        SimulatedEcu Module(byte address, string sgbd, ushort index, string family, int part, byte supplier = 0x05) =>
            new(address, Identification(part, index, family, new DateOnly(2009, 3, 12), supplier))
            {
                VariantSource = () => variants?.Invoke(sgbd),
            };

        var jbe = Module(0x00, "jbbf87", 0x08C0, "JB", 9_999_001);
        var airbag = Module(0x01, "mrs5", 0x08E0, "GZ", 9_999_002);
        var dde = Module(0x12, "d71n47c0", 0x0040, "WB", 9_999_003);
        var pump = Module(0x17, "ekpm60_3", 0x0612, "LI", 9_999_004);
        var dsc = Module(0x29, "dsc_87", 0x05B3, "HB", 9_999_005);
        var eps = Module(0x30, "eps_90", 0x0940, "RD", 9_999_006);
        var cas = Module(0x40, "cas", 0x06A0, "SA", 9_999_007);
        var phone = Module(0x55, "ulf2_hi", 0x1030, "UE", 9_999_008);
        var rain = Module(0x56, "fzd_87", 0x05A0, "HC", 9_999_009);
        var cluster = Module(0x60, "komb87", 0x08D0, "RP", 9_999_010);
        var gateway = Module(0x62, "rad2_gw", 0x0AC0, "KD", 9_999_011);
        var radio = Module(0x63, "rad2", 0x0FA8, "KC", 9_999_012);
        var parking = Module(0x64, "pdc_87", 0x09E0, "GR", 9_999_013);
        var lights = Module(0x72, "frm_87", 0x05C1, "RL", 9_999_014);
        var climate = Module(0x78, "ihka87", 0x05D0, "GU", 9_999_015);
        var unknown = new SimulatedEcu(0x92, [0x5A, 0x80]);

        cas.Vin = DemoVin;
        jbe.Faults.Add(new SimulatedFault(0xA6D1, 0x24) { MileageKm = 180_000 });
        dde.Faults.Add(new SimulatedFault(0x4CE0, 0xE1) { MileageKm = 186_400, ReturnsAfterClear = true });
        dde.Faults.Add(new SimulatedFault(0x4A5E, 0x21) { MileageKm = 171_200 });
        dde.Faults.Add(new SimulatedFault(0x480A, 0x41) { MileageKm = 186_000 });
        cas.Faults.Add(new SimulatedFault(0xD904, 0x28) { MileageKm = 150_000 });
        cas.InfoMemory.Add((0x9400, 0x20));
        lights.Faults.Add(new SimulatedFault(0x9CB2, 0x24) { MileageKm = 176_000 });
        lights.Faults.Add(new SimulatedFault(0x9CCE, 0x22) { MileageKm = 182_400 });

        // Qué es, cuánto queda (×10 km o días), unidad (1 distancia, 2 tiempo), reinicios, %, total en miles de km.
        dde.ServiceIntervals = Intervals((0x01, 1_200, 1, 5, 40, 30), (0x07, 8_976, 1, 0, 49, 180));
        dsc.ServiceIntervals = Intervals((0x02, 4_100, 1, 2, 62, 66), (0x06, 3_400, 1, 2, 37, 92));
        cluster.ServiceIntervals = Intervals((0x03, 210, 2, 3, 58, 0), (0x11, 420, 2, 3, 55, 0));
        climate.ServiceIntervals = Intervals((0x04, 800, 1, 4, 30, 30));

        return new SimulatedCar(
        [
            jbe, airbag, dde, pump, dsc, eps, cas, phone, rain, cluster, gateway, radio, parking, lights, climate,
            unknown,
        ]);
    }

    /// <summary>
    /// Un F31 inventado con 14 módulos. Las direcciones y los índices son los de la tabla de asignación de BMW para poder
    /// reconocerlos; el resto de datos es inventado.
    /// </summary>
    private static SimulatedCar CreateTouring(Func<string, VariantData?>? variants)
    {
        SimulatedEcu Module(byte address, string sgbd, int index) => new(address, UdsIdentification(index))
        {
            Protocol = DiagnosticProtocol.Uds,
            Assembly = UdsAssembly(address),
            Values = address == KwpRequests.EngineAddress ? TouringEngine : new Dictionary<string, double>(),
            VariantSource = () => variants?.Invoke(sgbd),
        };

        var airbag = Module(0x01, "acsm4", 0x0F16E0);
        var tailgate = Module(0x0D, "hkfm11", 0x0F1738);
        var gateway = Module(0x10, "zgw_01", 0x0F1310);
        var dde = Module(0x12, "d72n47a0", 0x0F1740);
        var chassis = Module(0x1C, "icm_25", 0x0F1650);
        var dsc = Module(0x29, "dsc_25", 0x0F1860);
        var steering = Module(0x30, "eps_20", 0x0F1800);
        var front = Module(0x40, "fem_20", 0x0F16B0);
        var roof = Module(0x56, "fzd_20", 0x0F16D0);
        var cluster = Module(0x60, "komb25", 0x0F1634);
        var radio = Module(0x63, "entrynav", 0x0F1BE0);
        var knob = Module(0x67, "zbel20", 0x0F18B0);
        var rear = Module(0x72, "rem_20", 0x0F16C0);
        var climate = Module(0x78, "ihka20", 0x0F17C0);

        gateway.Vin = DemoTouringVin;
        gateway.InfoMemory.Add((0x100001, 0x28));
        dde.Faults.Add(new SimulatedFault(0x242000, 0x2F)
        {
            MileageKm = 148_190, Frequency = 6, Counter = 0, Urgency = 1, Saved = [0x5955, 0x5205, 0x4202, 0x4C16],
        });
        dde.Faults.Add(new SimulatedFault(0x24E200, 0x28)
        {
            MileageKm = 146_720, Frequency = 2, Counter = 11, Saved = [0x5955, 0x5205, 0x4848, 0x4C16],
        });
        front.Faults.Add(new SimulatedFault(0x80402F, 0x28) { MileageKm = 141_030, Frequency = 1, Counter = 25, Saved = [0x4040, 0x4060] });
        rear.Faults.Add(new SimulatedFault(0x804911, 0x68) { MileageKm = 147_550, Frequency = 4, Counter = 2 });
        radio.Faults.Add(new SimulatedFault(0xB7F80F, 0x2F) { MileageKm = 148_310, Frequency = 1, Counter = 0 });

        return new SimulatedCar(CarModel.F31,
        [
            airbag, tailgate, gateway, dde, chassis, dsc, steering, front, roof, cluster, radio, knob, rear, climate,
        ]);
    }

    /// <summary>
    /// Un Škoda Rapid inventado con 10 centralitas. Las direcciones son las de verdad; las piezas, los nombres, las averías y los
    /// valores, no. No necesita datos de nadie: sus tablas van en el programa.
    /// </summary>
    private static SimulatedCar CreateRapid()
    {
        static SimulatedEcu Module(byte address, string name) => new(address, null)
        {
            Protocol = address == ObdRequests.EngineAddress ? DiagnosticProtocol.Obd : DiagnosticProtocol.Vag,
            Labels = ($"9X0907{address:X2}0A", $"0{address:X2}1", name),
            Vin = address == ObdRequests.EngineAddress ? DemoRapidVin : null,
        };

        var engine = Module(0x01, "Motor demo");
        var brakes = Module(0x03, "Frenos demo");
        var body = Module(0x09, "BCM demo");
        var radio = Module(0x5F, "Radio demo");

        // Confirmada, pendiente y permanente: sigue fallando y el testigo está encendido.
        engine.Faults.Add(new SimulatedFault(0x0171,
            FaultStatus.ObdConfirmed | FaultStatus.ObdPending | FaultStatus.ObdPermanent));
        engine.Faults.Add(new SimulatedFault(0x0302, FaultStatus.ObdPending));
        brakes.Faults.Add(new SimulatedFault(0x004A21, 0x28) { MileageKm = 91_240, Frequency = 1, Counter = 24 });
        body.Faults.Add(new SimulatedFault(0x9A1A15, 0x2F) { MileageKm = 96_310, Frequency = 7, Counter = 40 });
        radio.Faults.Add(new SimulatedFault(0xC11400, 0x28) { MileageKm = 95_870, Frequency = 2, Counter = 31 });

        return new SimulatedCar(CarModel.Rapid,
        [
            engine, brakes, Module(0x08, "Clima demo"), body, Module(0x10, "PDC demo"), Module(0x15, "Airbag demo"),
            Module(0x17, "Cuadro demo"), Module(0x19, "Pasarela demo"), Module(0x44, "Direccion demo"), radio,
        ]);
    }

    /// <summary>Lo que distingue al F31 inventado del E90: kilómetros y estado del filtro de partículas.</summary>
    private static readonly Dictionary<string, double> TouringEngine = new()
    {
        ["ISKME"] = 148_320,
        ["PCBS_lSumDPFChng"] = 148_320,
        ["PCBS_lDistanceOut"] = 96_400,
        ["IDSLRE"] = 212_400,
        ["IKMZWREG"] = 455,
        ["IMRUP"] = 8.4,
        ["IMPAS"] = 8.1,
        ["PFltRgn_ctRgnSucEEP_mp"] = 318,
        ["PFltRgn_tiSnceRgn"] = 14_700,
        ["IKMRE0"] = 148_107_600,
        ["IKMRE1"] = 147_655_000,
        ["IKMRE2"] = 147_190_000,
        ["IKMRE3"] = 146_760_000,
        ["IKMRE4"] = 146_270_000,
    };

    /// <summary>Respuesta a <c>22 F1 50</c>: el índice de la variante y nada más.</summary>
    public static byte[] UdsIdentification(int variantIndex) =>
        [0x62, 0xF1, 0x50, (byte)(variantIndex >> 16), (byte)(variantIndex >> 8), (byte)variantIndex];

    /// <summary>Respuesta inventada a <c>22 F1 01</c>, tan larga como las de una grabación: cabecera y ocho bytes por pieza.</summary>
    private static byte[] UdsAssembly(byte address)
    {
        const byte pieces = 7;
        var answer = new List<byte> { 0x62, 0xF1, 0x01, 0x01, 0x01, 0x00, pieces, 0x15, 0x02, 0x10, 0x00, 0x00, 0x00, 0x00 };
        for (byte piece = 1; piece <= pieces; piece++)
        {
            answer.AddRange([piece, 0x00, 0x00, address, piece, 0x01, 0x02, 0x03]);
        }

        return [.. answer];
    }

    /// <summary>Respuesta a <c>1A 80</c> con la estructura del anexo E.</summary>
    public static byte[] Identification(
        int partNumber, ushort variantIndex, string family, DateOnly date, byte supplier,
        byte hardware = 0x0A, byte coding = 0x05)
    {
        static byte[] Bcd(string digits) => Convert.FromHexString(digits);

        return
        [
            0x5A, 0x80, 0x00, 0x00,
            .. Bcd(partNumber.ToString("D8")),
            hardware, coding,
            (byte)(variantIndex >> 8), (byte)variantIndex,
            (byte)family[0], (byte)family[1],
            .. Bcd(date.ToString("yyyyMMdd")),
            supplier,
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09,
        ];
    }

    private static byte[] Intervals(params (byte Kind, int Remaining, byte Unit, byte Resets, byte Percent, byte Total)[] entries)
    {
        var answer = new List<byte> { 0x62, 0x10, 0x01 };
        foreach (var e in entries)
        {
            answer.AddRange([
                e.Kind, (byte)(e.Remaining >> 8), (byte)e.Remaining, e.Unit, e.Resets, e.Percent, e.Total,
                (byte)(e.Unit == 2 ? 7 : 0), (byte)(e.Unit == 2 ? 27 : 0), 0x00, 0x00, 0x00,
            ]);
        }

        return [.. answer];
    }
}
