using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.CableSimulator;

/// <summary>Las centralitas de un coche simulado.</summary>
public sealed class SimulatedCar
{
    public SimulatedCar(IEnumerable<SimulatedEcu> ecus) => Ecus = [.. ecus.OrderBy(e => e.Address)];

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

    public IEnumerable<SimulatedEcu> Targets(byte target) =>
        target == BmwFastFrame.FunctionalAddress ? Ecus : Ecus.Where(e => e.Address == target);

    /// <summary>Bastidor claramente falso (contiene I, que ningún bastidor real usa).</summary>
    public const string DemoVin = "VINDEPRUEBA000001";

    /// <summary>
    /// Un E90 inventado con 16 módulos. Las direcciones, índices y familias son los de la tabla de
    /// asignación de BMW para poder reconocerlos; el resto de datos es inventado. La dirección
    /// <c>92</c> contesta con una identificación vacía, como en el coche grabado.
    /// </summary>
    /// <param name="variants">Perfil con el que sintetizar detalles y datos en vivo.</param>
    public static SimulatedCar CreateDemo(Func<string, VariantData?>? variants = null)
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
