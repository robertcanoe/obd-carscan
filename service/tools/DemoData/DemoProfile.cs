using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.DemoData;

/// <summary>
/// Perfil mínimo para los coches simulados. Nombres, textos y datos inventados; las escalas de los
/// ejemplos del anexo E y los parámetros del anexo A sirven para reproducir sus resultados.
/// </summary>
public static class DemoProfile
{
    private static readonly Lazy<(string Path, ProfileStore Store)> Built = new(Build);

    public static ProfileStore Store => Built.Value.Store;

    /// <summary>Ruta del perfil generado (compartido entre pruebas; no se debe modificar).</summary>
    public static string Path => Built.Value.Path;

    public static VariantData Variant(string sgbd) =>
        Store.Variant(sgbd) ?? throw new InvalidOperationException($"Falta la variante {sgbd}.");

    /// <summary>El E90 simulado.</summary>
    public static SimulatedCar CreateCar() => CreateCar(CarModel.E90);

    public static SimulatedCar CreateCar(CarModel model) => SimulatedCar.CreateDemo(model, sgbd => Store.Variant(sgbd));

    /// <summary>El E90 con otra variante de DDE.</summary>
    public static SimulatedCar CarWithEngine(string sgbd, ushort index) => CreateCar().With(new SimulatedEcu(0x12,
        SimulatedCar.Identification(9_999_003, index, "WB", new DateOnly(2009, 3, 12), 0x05))
    {
        VariantSource = () => Variant(sgbd),
    });

    private static (string, ProfileStore) Build()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-test-").FullName;
        var profile = System.IO.Path.Combine(directory, "perfil.sqlite");
        Write(profile);
        var store = ProfileStore.TryOpen(profile, out var problem)
            ?? throw new InvalidOperationException(problem);
        return (profile, store);
    }

    /// <summary>Genera el perfil inventado en la ruta indicada.</summary>
    public static void Write(string profile)
    {
        var source = profile + ".origen";
        Source().Write(source);
        ProfileBuilder.Build(source, profile, "prueba");
        File.Delete(source);
    }

    public static MiniSource Source()
    {
        var s = new MiniSource();
        Vehicle(s);
        Engine(s);
        Body(s);
        Chassis(s);
        AnnexExamples(s);
        Symptoms(s);
        Services(s);
        Touring(s);
        s.Table("t_pcod", "PCODETEXTE", ["PCODE", "STRING", "TEXT"],
            ["0x0299", "P0299", "Prueba: presión de sobrealimentación baja"],
            ["0x2002", "P2002", "Prueba: eficiencia del filtro de partículas"]);
        return s;
    }

    private static void Vehicle(MiniSource s)
    {
        foreach (var (sgbd, address, index, family) in new (string, byte, ushort, string)[]
        {
            ("jbbf87", 0x00, 0x08C0, "JB"), ("mrs5", 0x01, 0x08E0, "GZ"), ("d71n47c0", 0x12, 0x0040, "WB"),
            ("ekpm60_3", 0x17, 0x0612, "LI"), ("dsc_87", 0x29, 0x05B3, "HB"), ("eps_90", 0x30, 0x0940, "RD"),
            ("cas", 0x40, 0x06A0, "SA"), ("ulf2_hi", 0x55, 0x1030, "UE"), ("fzd_87", 0x56, 0x05A0, "HC"),
            ("komb87", 0x60, 0x08D0, "RP"), ("rad2_gw", 0x62, 0x0AC0, "KD"), ("rad2", 0x63, 0x0FA8, "KC"),
            ("pdc_87", 0x64, 0x09E0, "GR"), ("ihka87", 0x78, 0x05D0, "GU"),
        })
        {
            s.Variant(sgbd).Route(sgbd, address, index, family);
        }

        // Solo figura con un chasis de otra serie, pero BMW la monta en la familia E89X.
        s.Variant("frm_87").Route("frm_87", 0x72, 0x05C1, "RL", "[\"E70\"]").InFamily("frm_87");
        // Una moto: no debe entrar en el perfil.
        s.Variant("moto").Route("moto", 0x12, 0x0040, "WB", "[\"K25\"]");
        // Sin dirección de asignación: se ignora sin fallar.
        s.RouteWithoutAddress("cas");
        // Mismo índice que la DDE, pero de otra familia: no es la misma centralita.
        s.Variant("otra_familia").Route("otra_familia", 0x12, 0x0040, "XX");
        // Otra DDE madura con la presión diferencial del filtro en otra escala (T-301).
        s.Variant("d70n47b0").Route("d70n47b0", 0x12, 0x0041, "WB");
        // Versión sin madurar de la DDE.
        s.Variant("d71n47a0", "0.020").Route("d71n47a0", 0x12, 0x0011, "WB");
    }

    private static void Engine(MiniSource s)
    {
        const string dde = "d71n47c0";
        s.Fault(dde, 0x4CE0, "Prueba: sistema del filtro de partículas")
            .Fault(dde, 0x4A5E, "4A5E Prueba: bujía de precalentamiento del cilindro 2")
            .Fault(dde, 0x480A, "Prueba: filtro de partículas saturado")
            .Fault(dde, 0x4521, "Prueba: regulación de la presión de carga")
            // Mismo sitio y causas opuestas, como los códigos del filtro en la DDE de verdad.
            .Fault(dde, 0x4165, "Prueba: filtro de partículas")
            .Fault(dde, 0x4166, "Prueba: filtro de partículas");
        s.Table(dde, "FARTTYP", ["ORT", "MAX", "MIN", "SIG", "PLAUS"],
            ["0x4CE0", "0x1001", "0x0000", "0x0000", "0x0000"], ["0x4A5E", "0x1002", "0x0000", "0x0000", "0x0000"],
            ["0x480A", "0x1003", "0x0000", "0x0000", "0x0000"], ["0x4521", "0x1004", "0x1005", "0x0000", "0x0000"],
            ["0x4165", "0x1006", "0x0000", "0x0000", "0x0000"], ["0x4166", "0x1007", "0x0000", "0x0000", "0x0000"],
            ["0xXYXY", "0x0000", "0x0000", "0x0000", "0x0000"]);
        s.Table(dde, "FARTTEXTEINDIVIDUELL", ["ARTNR", "ARTTEXT"],
            ["0x1001", "Prueba: regeneración de protección activada"], ["0x1002", "Prueba: circuito abierto"],
            ["0x1003", "Prueba: contrapresión alta"], ["0x1004", "Prueba: presión &gt; consigna"],
            ["0x1005", "Prueba: presión &lt; consigna"], ["0x1006", "Prueba: filtro obstruido"],
            ["0x1007", "Prueba: filtro ausente"]);
        s.Table(dde, "FARTTEXTEERWEITERT", ["ARTMASKE", "ARTNR", "ARTTEXT"],
            ["xxxx0000", "10000", "Prueba: sin entrada en la memoria paralela"],
            ["xxxx0001", "10001", "Prueba: con entrada en la memoria paralela"],
            ["xxx0xxxx", "20", "Prueba: no borrada antes"], ["xxx1xxxx", "21", "Prueba: borrada antes con un equipo"]);
        s.Table(dde, "FORTTEXTE", ["ORT", "ORTTEXT", "UW_1", "UW_2", "UW_3"],
            ["0x4CE0", "x", "0x0005", "0x0006", "0x0007"],
            ["0x4A5E", "x", "0x0005", "0x0006", "-"],
            ["0x480A", "x", "-", "-", "-"],
            ["0x4521", "x", "0x0005", "ZEIT", "-"],
            ["0x4165", "x", "-", "-", "-"], ["0x4166", "x", "-", "-", "-"]);
        s.Table(dde, "FUMWELTTEXTE", UwColumns,
            ["0x0005", "Prueba régimen", "rpm", "-", "unsigned int", "-", "1", "2", "0"],
            ["0x0006", "Prueba temperatura", "degC", "-", "unsigned char", "-", "1", "1", "-40"],
            ["0x0007", "Prueba presión de combustible", "bar", "-", "unsigned int", "-", "0.5", "1", "0"]);
        s.Table(dde, "FDETAILSTRUKTUR", ["NAME", "TYP"],
            ["F_ART_IND", "ja"], ["F_ART_ERW", "00021111"], ["F_PCODE", "ja"], ["F_PCODE7", "nein"],
            ["F_HFK", "ja"], ["F_LZ", "ja"], ["F_UWB_ERW", "ja"]);
        s.Table(dde, "LIEFERANTEN", ["LIEF_NR", "LIEF_TEXT"],
            ["0x01", "Antigua =&gt; Nueva"], ["0x08", "Fábrica de prueba"], ["0xFF", "desconocido"]);
        s.Table(dde, "MESSWERTETAB",
            ["ARG", "ID", "DATENTYP", "L/H", "EINHEIT", "MUL", "DIV", "ADD", "INFO"],
            Parameters());
        s.Table(dde, "CBSKENNUNG", CbsColumns,
            ["0x01", "OEL", "Prueba aceite de motor"], ["0x07", "PART", "Prueba filtro de partículas"]);
        // La otra DDE: mismos identificadores; la presión diferencial, con otra escala.
        s.Table("d70n47b0", "MESSWERTETAB",
            ["ARG", "ID", "DATENTYP", "L/H", "EINHEIT", "MUL", "DIV", "ADD", "INFO"],
            ["INMOT", "0x1881", "unsigned int", "-", "rpm", "0.5", "1", "0", "Prueba INMOT"],
            ["IUBAT2", "0x012C", "unsigned int", "-", "mV", "0.389105", "1", "0", "Prueba IUBAT2"],
            ["OBD_PID0D_VehV_vSens", "0x000D", "unsigned char", "-", "km/h", "1", "1", "0", "Prueba velocidad"],
            ["IPDIP", "0x0424", "unsigned int", "-", "hPa", "1", "1", "0", "Prueba IPDIP"]);
    }

    /// <summary>Textos de síntoma inventados, uno por cada valor de los cuatro bits bajos del estado.</summary>
    private static void Symptoms(MiniSource s)
    {
        foreach (var sgbd in s.Variants)
        {
            s.Table(sgbd, "FARTTEXTE", ["ARTNR", "ARTTEXT"],
                ["0x00", "Prueba: sin síntoma"], ["0x01", "Prueba: señal alta"], ["0x02", "Prueba: señal baja"],
                ["0x04", "Prueba: sin señal"], ["0x08", "Prueba: señal no plausible"]);
        }

        // Otra variante con causas propias y las columnas en otro orden, como la IHKA de verdad.
        s.Fault("ihka87", 0x9C48, "Prueba: motor de una trampilla");
        s.Table("ihka87", "FARTTYP", ["ORT", "PLAUS", "SIG", "MIN", "MAX"],
            ["0x9C48", "0x001C", "0x000B", "0x000A", "0x0009"]);
        s.Table("ihka87", "FARTTEXTEINDIVIDUELL", ["ARTNR", "ARTTEXT"],
            ["0x0009", "Prueba: fallo interno"], ["0x000A", "Prueba: bloqueo"], ["0x000B", "Prueba: no contesta"],
            ["0x001C", "Prueba: paso erróneo"]);
    }

    /// <summary>Qué servicios documenta cada variante, según la base de datos de verdad.</summary>
    private static void Services(MiniSource s)
    {
        foreach (var sgbd in new[] { "jbbf87", "jbbf70", "ekpm60_3", "eps_90", "cas", "ulf2_hi", "fzd_87", "frm_70" })
        {
            s.Services(sgbd, info: true, clear: true);
        }

        foreach (var sgbd in new[] { "mrs5", "rad2_gw", "rad2", "frm_87" })
        {
            s.Services(sgbd, info: true);
        }

        foreach (var sgbd in new[] { "dsc_87", "komb87", "ihka87" })
        {
            s.Services(sgbd, intervals: true, clear: true);
        }

        foreach (var sgbd in new[] { "d71n47c0", "d70n47b0", "d71n47a0" })
        {
            s.Services(sgbd, info: true, intervals: true, clear: true);
        }

        s.Services("pdc_87");
    }

    /// <summary>
    /// Las centralitas del F31. Su DDE publica los mismos valores que la del E90, con otros identificadores: aquí van tal cual los
    /// da BMW, porque también se comprueba que solo se piden los de su tramo.
    /// </summary>
    private static void Touring(MiniSource s)
    {
        const string dde = "d72n47a0";
        foreach (var (sgbd, address, index) in new (string, byte, int)[]
        {
            ("acsm4", 0x01, 0x0F16E0), ("hkfm11", 0x0D, 0x0F1738), ("zgw_01", 0x10, 0x0F1310), (dde, 0x12, 0x0F1740),
            ("icm_25", 0x1C, 0x0F1650), ("dsc_25", 0x29, 0x0F1860), ("eps_20", 0x30, 0x0F1800), ("fem_20", 0x40, 0x0F16B0),
            ("fzd_20", 0x56, 0x0F16D0), ("komb25", 0x60, 0x0F1634), ("entrynav", 0x63, 0x0F1BE0), ("zbel20", 0x67, 0x0F18B0),
            ("rem_20", 0x72, 0x0F16C0), ("ihka20", 0x78, 0x0F17C0),
        })
        {
            s.Variant(sgbd).RouteUds(sgbd, address, index).UdsServices(sgbd);
        }

        s.Engine(dde, "N47");
        // Otro motor de la misma generación: no puede ser el del F31 y no debe entrar en el perfil.
        s.Variant("motor_ajeno").RouteUds("motor_ajeno", 0x12, 0x0F9990).Engine("motor_ajeno", "N55");

        s.Fault(dde, 0x242000, "Prueba: bujía de precalentamiento del cilindro 1, circuito abierto")
            .Fault(dde, 0x24E200, "Prueba: termostato, temperatura demasiado baja")
            .Fault("fem_20", 0x80402F, "Prueba: batería muy descargada")
            .Fault("rem_20", 0x804911, "Prueba: calefacción del asiento del conductor, línea cortada")
            .Fault("entrynav", 0xB7F80F, "Prueba: antena GPS, circuito abierto")
            .Info("zgw_01", 0x100001, "Prueba: entrada informativa");
        s.Table(dde, "FUMWELTTEXTE", UwColumns,
            ["0x5955", "Prueba régimen", "rpm", "-", "unsigned int", "-", "0.5", "1", "0"],
            ["0x5205", "Prueba temperatura del motor", "degC", "-", "unsigned char", "-", "1", "1", "-40"],
            ["0x4202", "Prueba tensión de la batería", "mV", "-", "unsigned char", "-", "100", "1", "0"],
            ["0x4848", "Prueba temperatura del aire", "degC", "-", "unsigned char", "-", "1", "1", "-50"],
            ["0x4C16", "Prueba velocidad", "km/h", "-", "unsigned char", "-", "1", "1", "0"],
            // Un bloque interno de tres bytes sin escala, y uno que nadie sabe cuánto ocupa.
            ["0x4F00", "Prueba bloque interno", "-", "-", "3", "-", "-", "-", "-"],
            ["0x4F01", "Prueba dato sin tamaño", "-", "-", "data[n]", "-", "-", "-", "-"]);
        s.Table("fem_20", "FUMWELTTEXTE", UwColumns,
            ["0x4040", "Prueba tensión de a bordo", "V", "-", "unsigned char", "-", "1", "1", "0"],
            ["0x4041", "Prueba estado del contacto", "0-n", "-", "0xFF", "TAB_CONTACTO", "1", "1", "0"],
            ["0x4060", "Prueba temperatura exterior", "degC", "-", "unsigned char", "-", "1", "1", "-40"]);
        s.Table("fem_20", "TAB_CONTACTO", ["WERT", "TEXT"], ["0x00", "quitado"], ["0x01", "puesto"]);
        s.Table(dde, "SG_FUNKTIONEN",
            [
                "ARG", "ID", "RESULTNAME", "INFO", "EINHEIT", "LABEL", "L/H", "DATENTYP", "NAME", "MUL", "DIV", "ADD", "SG_ADR",
                "SERVICE", "ARG_TABELLE", "RES_TABELLE",
            ],
            [
                .. Parameters().Select(p => Reading(p[0]!, TouringIds[p[0]!], p[2]!, p[4]!, p[5]!, p[7]!)),
                // Lo que no es un valor suelto: una orden, una lectura con argumentos y una que devuelve una tabla.
                ["ORDEN", "0x4F10", "-", "Prueba orden", "-", "-", "-", "-", "-", "-", "-", "-", "12", "31", "-", "-"],
                ["CON_ARG", "0x4F11", "-", "Prueba argumentos", "-", "-", "-", "unsigned int", "-", "1", "1", "0", "12", "22", "ARG_X", "-"],
                ["CON_TABLA", "0x4F12", "-", "Prueba tabla", "-", "-", "-", "unsigned int", "-", "1", "1", "0", "12", "22", "-", "RES_X"],
            ]);
    }

    private static string?[] Reading(string name, int id, string type, string unit, string mul, string add) =>
    [
        name, $"0x{id:X4}", $"STAT_{name}_WERT", $"Prueba {name}", unit, name, "-", type, "-", mul, "-", add, "12", "22;2C", "-", "-",
    ];

    /// <summary>Los identificadores de esos mismos valores en la DDE del F31.</summary>
    private static readonly Dictionary<string, int> TouringIds = new()
    {
        ["INMOT"] = 0x5955, ["OBD_PID0D_VehV_vSens"] = 0x520D, ["IFPWG"] = 0x4232, ["OBD_PID05_CEngDsT_tSens"] = 0x5205,
        ["ITMOT"] = 0x4BC3, ["ITOEL"] = 0x4517, ["ITKRS"] = 0x4459, ["ITLAL"] = 0x4843, ["ITUMG"] = 0x50A6, ["IUBAT2"] = 0x4200,
        ["IIBAT"] = 0x4286, ["IPLAD"] = 0x4841, ["SPLAD"] = 0x42C8, ["IPUMG"] = 0x4CF0, ["IPRDR"] = 0x4746, ["SPRDR"] = 0x4715,
        ["OBD_PID10_AFS_dmSens"] = 0x5210, ["ILMMG"] = 0x47DD, ["SLMMG"] = 0x4872, ["IMEIA"] = 0x45D4, ["IMOAK"] = 0x48A5,
        ["IAAGR"] = 0x4C8D, ["ITAVO"] = 0x44F2, ["ITAVP1"] = 0x44EF, ["IPDIP"] = 0x44F8, ["IMRUP"] = 0x44BE, ["IMPAS"] = 0x44C1,
        ["IDSLRE"] = 0x44BF, ["IKMZWREG"] = 0x44C7, ["PFltRgn_numRgn"] = 0x44BB, ["CoEOM_stOpModeAct"] = 0x467E,
        ["ISRBF"] = 0x44C2, ["PCBS_lDistanceOut"] = 0x4C78, ["ISOED"] = 0x4B61, ["ISKME"] = 0x46B1, ["IKMRE0"] = 0x44D1,
        ["IKMRE1"] = 0x44D2, ["IKMRE2"] = 0x44D3, ["IKMRE3"] = 0x44D4, ["IKMRE4"] = 0x44D5, ["PFltRgn_tiSnceRgn"] = 0x44B7,
        ["PFltRgn_ctRgnSucEEP_mp"] = 0x44B8, ["PCBS_lSumDPFChng"] = 0x4C79, ["IUBAT"] = 0x5242, ["IVKMH"] = 0x4C14,
        ["OBD_PID0C_Epm_nEngRaw"] = 0x520C, ["T15_stRaw"] = 0x4FAD,
    };

    /// <summary>Los parámetros del anexo A (nombre, identificador, tipo, unidad y escala).</summary>
    private static string?[][] Parameters()
    {
        static string?[] P(string name, int id, string type, string unit, string mul, string add = "0") =>
            [name, $"0x{id:X4}", type, "-", unit, mul, "1", add, $"Prueba {name}"];
        const string u8 = "unsigned char";
        const string u16 = "unsigned int";
        const string u32 = "unsigned long";
        return
        [
            P("INMOT", 0x1881, u16, "rpm", "0.5"), P("OBD_PID0D_VehV_vSens", 0x000D, u8, "km/h", "1"),
            P("IFPWG", 0x015E, u16, "%", "0.001526"), P("OBD_PID05_CEngDsT_tSens", 0x0005, u8, "degC", "1", "-40"),
            P("ITMOT", 0x0AF1, u16, "degC", "0.1", "-273.14"), P("ITOEL", 0x0458, u16, "degC", "0.01", "-100"),
            P("ITKRS", 0x0385, u16, "degC", "0.01", "-50"), P("ITLAL", 0x076F, u16, "degC", "0.01", "-100"),
            P("ITUMG", 0x0FD2, u16, "degC", "0.1", "-273.14"), P("IUBAT2", 0x012C, u16, "mV", "0.389105"),
            P("IIBAT", 0x01B2, u16, "A", "0.08", "-200"), P("IPLAD", 0x076D, u16, "hPa", "0.091554"),
            P("SPLAD", 0x01F4, u16, "hPa", "0.091554"), P("IPUMG", 0x0C1C, u16, "hPa", "0.030518"),
            P("IPRDR", 0x0672, u16, "bar", "0.045777"), P("SPRDR", 0x0641, u16, "bar", "0.045777"),
            P("OBD_PID10_AFS_dmSens", 0x0010, u16, "g/s", "0.01"), P("ILMMG", 0x0709, u16, "mg/hub", "0.024414"),
            P("SLMMG", 0x079E, u16, "mg/hub", "0.030518"), P("IMEIA", 0x0500, u16, "mg/hub", "0.003052", "-100"),
            P("IMOAK", 0x07D1, u16, "Nm", "0.114443", "-2500"), P("IAAGR", 0x0BB9, u16, "%", "0.001526"),
            P("ITAVO", 0x041E, u16, "degC", "0.031281", "-50"), P("ITAVP1", 0x041B, u16, "degC", "0.031281", "-50"),
            P("IPDIP", 0x0424, u16, "hPa", "0.045777", "-1000"), P("IMRUP", 0x03EA, u16, "g", "0.015259"),
            P("IMPAS", 0x03ED, u16, "g", "0.01"), P("IDSLRE", 0x03EB, u32, "m", "1"),
            P("IKMZWREG", 0x03F3, u16, "km", "1"), P("PFltRgn_numRgn", 0x0404, u8, "-", "1"),
            P("CoEOM_stOpModeAct", 0x05AA, u32, "hex", "1"), P("ISRBF", 0x03EE, u8, "-", "1"),
            P("PCBS_lDistanceOut", 0x0BA4, u16, "km", "10"), P("ISOED", 0x0ABE, u16, "-", "1"),
            P("ISKME", 0x05DD, u32, "km", "1"), P("IKMRE0", 0x03FD, u32, "m", "1"),
            P("IKMRE1", 0x03FE, u32, "m", "1"), P("IKMRE2", 0x03FF, u32, "m", "1"),
            P("IKMRE3", 0x0400, u32, "m", "1"), P("IKMRE4", 0x0401, u32, "m", "1"),
            P("PFltRgn_tiSnceRgn", 0x0408, u32, "s", "1"), P("PFltRgn_ctRgnSucEEP_mp", 0x0407, u16, "-", "1"),
            P("PCBS_lSumDPFChng", 0x0BA5, u32, "km", "10"),
            // Los que contrastan la tensión, la velocidad, el régimen y el contacto antes de escribir.
            P("IUBAT", 0x0042, u16, "Volt", "0.001"), P("IVKMH", 0x0B40, u16, "km/h", "0.004578"),
            P("OBD_PID0C_Epm_nEngRaw", 0x000C, u16, "rpm", "0.25"), P("T15_stRaw", 0x0EDA, u8, "-", "1"),
        ];
    }

    private static void Body(MiniSource s)
    {
        s.Fault("jbbf87", 0xA6D1, "Prueba: bomba de agua auxiliar");
        Detail(s, "jbbf87", symptom: true, frequency: true, counter: true, environment: true);
        s.Table("jbbf87", "FUMWELTMATRIX", ["ORT", "UW1_NR", "UW2_NR"], ["default", "0x01", "0x02"]);
        s.Table("jbbf87", "FUMWELTTEXTE", UwColumns,
            ["0x01", "Prueba tensión", "Volt", "-", "unsigned char", "-", "18", "255", "0"],
            ["0x02", "Prueba terminal", "-", "-", "0x04", "KLEMME", "1", "1", "0"]);
        s.Table("jbbf87", "KLEMME", ["WERT", "UWTEXT"], ["0x00", "desconectado"], ["0x01", "conectado"]);

        s.Fault("cas", 0xD904, "Prueba: fallo de línea en el bus").Info("cas", 0x9400, "Prueba: entrada informativa");
        Detail(s, "cas", symptom: false, frequency: true, counter: false, environment: false);

        s.Fault("frm_87", 0x9CB2, "Prueba: potenciómetro de altura de faros")
            .Fault("frm_87", 0x9CCE, "Prueba: batería descargada");
        Detail(s, "frm_87", symptom: false, frequency: true, counter: false, environment: true);
        s.Table("frm_87", "FUMWELTMATRIX", ["ORT", "UW1_NR", "UW2_NR"], ["default", "0x01", "0x03"]);
        s.Table("frm_87", "FUMWELTTEXTE", UwColumns,
            ["0x01", "Prueba tensión", "Volt", "-", "unsigned char", "-", "18", "255", "0"],
            ["0x03", "Prueba horas", "h", "-", "unsigned char", "-", "2", "1", "0"]);

        s.Table("komb87", "CBSKENNUNG", CbsColumns,
            ["0x03", "BR_FL", "Prueba líquido de frenos"], ["0x11", "TUEV", "Prueba inspección"]);
        s.Table("ihka87", "CBSKENNUNG", CbsColumns, ["0x04", "MIKRO", "Prueba filtro de habitáculo"]);
    }

    private static void Chassis(MiniSource s) =>
        s.Table("dsc_87", "CBSKENNUNG", CbsColumns,
            ["0x02", "BR_V", "Prueba pastillas delanteras"], ["0x06", "BR_H", "Prueba pastillas traseras"]);

    /// <summary>Estructuras de los tres detalles de ejemplo del anexo E (frm_70, jbbf70; cas ya está).</summary>
    private static void AnnexExamples(MiniSource s)
    {
        s.Variant("frm_70", "4.000").Route("frm_70", 0x72, 0x05B0, "RL");
        Detail(s, "frm_70", symptom: false, frequency: true, counter: false, environment: true);
        s.Table("frm_70", "FUMWELTMATRIX", ["ORT", "UW1_NR", "UW2_NR"], ["default", "0x01", "0x03"]);
        s.Table("frm_70", "FUMWELTTEXTE", UwColumns,
            ["0x01", "Prueba tensión", "Volt", "-", "unsigned char", "-", "18", "255", "0"],
            ["0x03", "Prueba horas", "h", "-", "unsigned char", "-", "2", "1", "0"]);

        s.Variant("jbbf70", "1.001").Route("jbbf70", 0x00, 0x0870, "JB");
        Detail(s, "jbbf70", symptom: true, frequency: true, counter: true, environment: true);
        s.Table("jbbf70", "FUMWELTMATRIX", ["ORT", "UW1_NR", "UW2_NR"], ["default", "0x01", "0x02"]);
        s.Table("jbbf70", "FUMWELTTEXTE", UwColumns,
            ["0x01", "Prueba velocidad", "km/h", "-", "unsigned int", "-", "1", "10", "0"],
            ["0x02", "Prueba tensión", "volt", "-", "unsigned int", "-", "6675", "240640", "0"]);
    }

    private static readonly string[] UwColumns =
        ["UWNR", "UWTEXT", "UW_EINH", "L/H", "UWTYP", "NAME", "MUL", "DIV", "ADD"];

    private static readonly string[] CbsColumns = ["NR", "CBS_K", "CBS_K_TEXT"];

    private static void Detail(MiniSource s, string sgbd, bool symptom, bool frequency, bool counter, bool environment)
    {
        static string?[] Field(string name, bool present) => [name, present ? "ja" : "nein"];
        s.Table(sgbd, "FDETAILSTRUKTUR", ["NAME", "TYP"],
            Field("F_ART_ERW", symptom), Field("F_PCODE", false), Field("F_HFK", frequency),
            Field("F_LZ", counter), Field("F_UWB_ERW", environment));
    }
}
