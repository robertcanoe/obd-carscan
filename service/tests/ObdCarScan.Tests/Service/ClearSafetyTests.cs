using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ObdCarScan.CableSimulator;
using ObdCarScan.Service;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>
/// Lo que podía salir mal al borrar averías según la auditoría: condiciones dadas por buenas sin datos, copias
/// incompletas, resultados que no eran y caídas a mitad de la operación.
/// </summary>
public sealed class ClearSafetyTests
{
    private static readonly byte[] Clear = ClearSetup.Clear;

    private static string Key(JsonElement prepared) => prepared.GetProperty("key").GetString()!;

    private static string Outcome(JsonElement result) => result.GetProperty("outcome").GetString()!;

    private static string Message(JsonElement result) => result.GetProperty("message").GetString()!;

    // --- Condiciones: lo que falta, lo imposible y lo que se contradice no se da por bueno.

    /// <summary>
    /// Cada caso cambia solo uno de los dos valores con los que se comprueba cada cosa. Regresión: con el régimen mal leído a
    /// cero y el alternador cargando se aceptaba «Motor parado».
    /// </summary>
    [Theory]
    [InlineData(0x000C, new byte[] { 0x0C, 0xF8 }, "engine", "no coinciden")] // 830 rpm por un lado, 0 por el otro.
    [InlineData(0x1881, new byte[] { 0x06, 0x7C }, "engine", "no coinciden")]
    [InlineData(0x1881, new byte[] { 0xFF, 0xFF }, "engine", "imposible")]
    [InlineData(0x0B40, new byte[] { 0x19, 0x99 }, "speed", "no coinciden")] // 30 km/h
    [InlineData(0x0B40, new byte[] { 0xFF, 0xFF }, "speed", "imposible")]
    [InlineData(0x0042, new byte[] { 0x2E, 0xE0 }, "voltage", "no coinciden")] // 12,0 V y 13,6 V
    [InlineData(0x0042, new byte[] { 0x00, 0x00 }, "voltage", "imposible")]
    [InlineData(0x012C, new byte[] { 0xFF, 0xFF }, "voltage", "imposible")]
    [InlineData(0x0EDA, new byte[] { 0x00 }, "ignition", "contacto está quitado")]
    public async Task Un_valor_que_no_cuadra_impide_borrar(int id, byte[] raw, string condition, string text)
    {
        await using var setup = await ClearSetup.Start();
        setup.Engine.LiveRaw[(ushort)id] = raw;

        var prepared = await setup.Prepare();

        Assert.Equal(JsonValueKind.Null, prepared.GetProperty("key").ValueKind);
        Assert.Equal([condition], ClearSetup.Unmet(prepared));
        Assert.Contains(prepared.GetProperty("conditions").EnumerateArray(),
            c => c.GetProperty("text").GetString()!.Contains(text, StringComparison.Ordinal));
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Sin_poder_leer_el_estado_del_coche_no_se_borra()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        setup.Cable.Behaviour = (_, data) => data is [0x2C, ..] ? Misbehaviour.ConditionsNotCorrect : Misbehaviour.None;

        var result = await setup.Executed(key);

        Assert.Equal("aborted", Outcome(result));
        Assert.Contains("No se han podido leer", Message(result), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    /// <summary>Una DDE conocida, pero sin los valores de contraste.</summary>
    [Fact]
    public async Task Si_a_la_DDE_le_falta_un_valor_no_se_da_por_bueno()
    {
        var car = DemoProfile.CreateCar();
        var ecus = car.Ecus.Where(e => e.Address != 0x12).ToList();
        var engine = new SimulatedEcu(0x12, SimulatedCar.Identification(9_999_003, 0x0041, "WB", new DateOnly(2009, 3, 12), 0x05))
        {
            VariantSource = () => DemoProfile.Variant("d70n47b0"),
        };
        engine.Faults.Add(new SimulatedFault(0x4CE0, 0x61));
        await using var setup = await ClearSetup.Start(car: new SimulatedCar([.. ecus, engine]));

        Assert.Contains("no tiene los valores", await setup.Refused(), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    // --- La copia: completa, guardada y todavía válida al enviar.

    /// <summary>Regresión: la copia se aceptaba sin el detalle de ninguna avería.</summary>
    [Fact]
    public async Task Sin_el_detalle_de_todas_las_averias_no_hay_copia_que_valga()
    {
        await using var setup = await ClearSetup.Start();
        setup.Cable.Behaviour = (_, data) => data is [0x17, 0x4A, 0x5E] ? Misbehaviour.ConditionsNotCorrect : Misbehaviour.None;

        var reason = await setup.Refused();

        Assert.Contains("detalle de 4A5E", reason, StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    /// <summary>Regresión: una avería aparecida mientras se confirmaba se borraba sin copia y sin decirlo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Si_las_averias_cambian_despues_de_la_copia_no_se_envia_nada(bool newFault)
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        if (newFault)
        {
            setup.Engine.Faults.Add(new SimulatedFault(0x4521, 0x61));
        }
        else
        {
            setup.Engine.Faults.Single(f => f.Code == 0x4A5E).Status = 0x61;
        }

        var result = await setup.Executed(key);

        Assert.Equal("aborted", Outcome(result));
        Assert.Contains("han cambiado", Message(result), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Si_el_bastidor_no_se_lee_o_es_otro_no_se_borra()
    {
        await using var setup = await ClearSetup.Start();
        setup.Cable.Car.Ecu(0x40).Vin = "VINDEPRUEBA00000B";
        Assert.Contains("no es el del coche escaneado", await setup.Refused(), StringComparison.Ordinal);

        setup.Cable.Car.Ecu(0x40).Vin = null;
        Assert.Contains("No se ha podido leer el bastidor", await setup.Refused(), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    // --- El resultado: lo dice la relectura.

    /// <summary>Regresión: «Borrado y comprobado: 0 borradas y 3 han vuelto» cuando no se había borrado ninguna.</summary>
    [Fact]
    public async Task Si_dice_que_si_y_no_borra_nada_se_dice()
    {
        await using var setup = await ClearSetup.Start();
        setup.Engine.IgnoresClear = true;

        var result = await setup.Executed(Key(await setup.Prepare()));

        Assert.Equal("incomplete", Outcome(result));
        Assert.Contains("no ha borrado nada", Message(result), StringComparison.Ordinal);
        Assert.All(ClearSetup.Results(result).Values, r => Assert.Equal("unchanged", r));
        Assert.Equal(1, setup.Writes);
    }

    /// <summary>Regresión: ocho avisos de «ocupada» se contaban como un rechazo, aunque la centralita borrase.</summary>
    [Fact]
    public async Task Una_centralita_que_pide_tiempo_muchas_veces_no_ha_rechazado_nada()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        setup.Cable.Script = (target, data) => !data.SequenceEqual(Clear)
            ? null
            : [.. Enumerable.Range(0, 12).Select(i => SimulatedFrame.From(target, 20 + (i * 40), 0x7F, 0x14, 0x78)),
                SimulatedFrame.From(target, 600, setup.Cable.Car.Ecu(target).Respond(data)!)];

        var result = await setup.Executed(key);

        Assert.Equal("verified", Outcome(result));
        Assert.Equal(1, setup.Writes);
    }

    [Fact]
    public async Task Si_pide_tiempo_y_se_calla_no_se_sabe()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        setup.Cable.Script = (target, data) => !data.SequenceEqual(Clear)
            ? null
            : [.. Enumerable.Range(0, 3).Select(i => SimulatedFrame.From(target, 20 + (i * 40), 0x7F, 0x14, 0x78))];

        var result = await setup.Executed(key);

        Assert.Equal("unknown", Outcome(result));
        Assert.Contains("pidió tiempo", Message(result), StringComparison.Ordinal);
        Assert.Equal(1, setup.Writes);
    }

    [Fact]
    public async Task Si_dice_que_no_pero_borra_no_se_da_por_rechazado()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        setup.Cable.Script = (target, data) =>
        {
            if (!data.SequenceEqual(Clear))
            {
                return null;
            }

            setup.Cable.Car.Ecu(target).Respond(data);
            return [SimulatedFrame.From(target, 5, 0x7F, 0x14, 0x22)];
        };

        var result = await setup.Executed(key);

        Assert.Equal("unknown", Outcome(result));
        Assert.Contains("algo ha cambiado", Message(result), StringComparison.Ordinal);
    }

    // --- El registro: antes de enviar, y sin tumbar el servicio si falla después.

    [Fact]
    public async Task Si_no_se_puede_anotar_que_se_va_a_borrar_no_se_borra()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        Sql(setup, "DROP TABLE operation_event");

        var result = await setup.Executed(key);

        Assert.Equal("aborted", Outcome(result));
        Assert.Contains("registro", Message(result), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    /// <summary>Regresión: un error de la base de datos con el borrado ya enviado cerraba el programa.</summary>
    [Fact]
    public async Task Un_fallo_del_disco_con_el_borrado_enviado_no_tumba_el_servicio_ni_pierde_el_resultado()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        Sql(setup, "DROP TABLE telegram; DROP TABLE audit; DROP TABLE fault; DROP TABLE scan_module; DROP TABLE module;");

        var result = await setup.Executed(key);

        Assert.Equal("verified", Outcome(result));
        Assert.Equal("cleared", ClearSetup.Results(result)["4A5E"]);
        Assert.Equal(JsonValueKind.Null, result.GetProperty("afterScanId").ValueKind);
        Assert.Equal(1, setup.Writes);
        Assert.Equal("connected", (await setup.Service.Session()).GetProperty("state").GetString());
    }

    private static void Sql(ClearSetup setup, string sql)
    {
        using var connection = new SqliteConnection(
            $"Data Source={Path.Combine(setup.Service.DataDirectory, "simulador.sqlite")};Pooling=False;Foreign Keys=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Regresión: al recargar la página durante un borrado se perdía cómo había acabado.</summary>
    /// <summary>
    /// Regresión: si entre la última comprobación y el envío pasaba tiempo (un disco ocupado, el portátil suspendido), se
    /// enviaba con lo que se sabía antes.
    /// </summary>
    [Fact]
    public async Task Si_pasa_el_tiempo_entre_comprobar_y_enviar_se_vuelve_a_comprobar()
    {
        await using var setup = await ClearSetup.Start();
        var key = Key(await setup.Prepare());
        var database = setup.Service.Service<Database>();
        SqliteConnection? other = null;
        var last = false;
        // Justo al comprobar el coche por última vez, otro programa ocupa la base de datos y el envío tiene que esperar.
        setup.Cable.Script = (_, data) =>
        {
            last |= data is [0x18, ..];
            if (last && other is null && data is [0x2C, 0x10, ..])
            {
                other = database.Open();
                other.Execute("BEGIN IMMEDIATE");
            }

            return null;
        };
        var running = setup.Executed(key);
        for (var i = 0; i < 200 && other is null; i++)
        {
            await Task.Delay(20);
        }

        setup.Cable.Car.EngineRunning = true;
        await Task.Delay(3_500);
        Assert.NotNull(other);
        other.Execute("ROLLBACK");
        await other.DisposeAsync();

        var result = await running;

        Assert.Equal("aborted", Outcome(result));
        Assert.Contains("Motor en marcha", Message(result), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task El_resultado_se_puede_volver_a_ver()
    {
        await using var setup = await ClearSetup.Start();
        Assert.Equal(HttpStatusCode.NoContent, (await setup.Service.Http.GetAsync("/api/operations/12/last")).StatusCode);

        var result = await setup.Executed(Key(await setup.Prepare()));
        var last = await setup.Service.Get("/api/operations/12/last");

        Assert.Equal(result.GetRawText(), last.GetProperty("result").GetRawText());
        Assert.Equal(0x12, last.GetProperty("address").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await setup.Service.Http.GetAsync("/api/operations/78/last")).StatusCode);
    }

    [Fact]
    public async Task Un_borrado_cortado_a_medias_se_reconoce_al_volver_a_arrancar()
    {
        var data = Directory.CreateTempSubdirectory("obd-carscan-cortado-").FullName;
        ServiceOptions Same(ServiceOptions o) => o with { Simulate = true, DataDirectory = data };
        var first = await RunningService.Start(configure: Same);
        long copy;
        await using (var window = await first.OpenWindow())
        {
            await first.Connect(window);
            copy = (await first.Scan(window)).GetProperty("scanId").GetInt64();
        }

        // Como lo deja un corte de luz: se anotó que se iba a enviar y nada más.
        first.Service<ObdCarScan.Service.Operations.OperationLog>().WillSend("corte", 0x12, "DDE", copy);
        first.Http.Dispose();
        await first.App.StopAsync();
        await first.App.DisposeAsync();
        SqliteConnection.ClearAllPools();

        await using var second = await RunningService.Start(configure: Same);

        var last = (await second.Get("/api/operations/12/last")).GetProperty("result");
        Assert.Equal("unknown", Outcome(last));
        Assert.Contains("se cerró mientras", Message(last), StringComparison.Ordinal);
        Assert.Equal(copy, last.GetProperty("copyScanId").GetInt64());
        Assert.Contains("borrado de averías interrumpido", (await second.Get("/api/audit")).GetRawText(), StringComparison.Ordinal);
    }

    // --- En un coche de verdad: nada se declara sin una lectura que lo respalde.

    /// <summary>Regresión: el hito 2 se podía declarar sin haber escaneado nunca, y valía para cualquier coche.</summary>
    [Fact]
    public async Task El_hito_2_exige_lecturas_guardadas_de_ese_coche()
    {
        await using var service = await RunningService.Start();
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        Task<HttpResponseMessage> Declare(bool lamp) => service.Send(HttpMethod.Put, "/api/milestones/hito2", window,
            new { intervalsMatch = true, lampTestMatch = lamp, scanMatches = true, engineCodesMatch = false });

        Assert.Equal(HttpStatusCode.Conflict, (await Declare(lamp: false)).StatusCode);

        await service.Scan(window);
        var refused = await Declare(lamp: true);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("bombilla", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var setup = new ClearSetup(service, window);
        await setup.LampTest();
        (await Declare(lamp: true)).EnsureSuccessStatusCode();
        var state = await service.Get("/api/milestones");
        Assert.True(state.GetProperty("hito2Passed").GetBoolean());
        Assert.DoesNotContain(SimulatedCar.DemoVin, state.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("9CC0 presente en la lectura", state.GetRawText(), StringComparison.Ordinal);

        // En otro coche no hay nada comprobado.
        service.Cable.Car.Ecu(0x40).Vin = "VINDEPRUEBA00000B";
        window.Forget();
        await service.Scan(window);
        Assert.False((await service.Get("/api/milestones")).GetProperty("hito2Passed").GetBoolean());
        Assert.Equal(0, (await setup.Availability("78")).GetArrayLength());
    }

    [Fact]
    public async Task En_un_coche_de_verdad_cada_exigencia_se_pide_por_su_orden()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x78).Faults.Add(new SimulatedFault(0x9C48, 0x24) { MileageKm = 170_000 });
        await using var setup = await ClearSetup.Start(simulate: false, car: car);
        async Task<string> Reason(string module) =>
            (await setup.Availability(module))[0].GetProperty("reason").GetString() ?? "disponible";

        // Sin el hito 2, ni aparece.
        Assert.Equal(0, (await setup.Availability("78")).GetArrayLength());
        await setup.LampTest();
        await setup.Json(HttpMethod.Put, "/api/milestones/hito2",
            new { intervalsMatch = true, lampTestMatch = true, scanMatches = true, engineCodesMatch = false });
        Assert.Contains("cargador", await Reason("78"), StringComparison.Ordinal);
        await setup.Json(HttpMethod.Put, "/api/milestones/charger", new { available = true });

        // Los valores de los que depende saber que está parado, contrastados en este coche y vistos moverse.
        Assert.Contains("Falta contrastar", await Reason("78"), StringComparison.Ordinal);
        var speed = await setup.Send(HttpMethod.Put, "/api/parameters/OBD_PID0D_VehV_vSens/validation", new { validated = true });
        Assert.Equal(HttpStatusCode.Conflict, speed.StatusCode);
        Assert.Contains("20 km/h", await speed.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        await setup.Qualify();

        // El primer borrado, en un módulo de confort; el motor, después.
        Assert.Equal("disponible", await Reason("78"));
        Assert.Contains("empieza por IHKA", await Reason("12"), StringComparison.Ordinal);
        Assert.Contains("empieza por IHKA", await setup.Refused("12"), StringComparison.Ordinal);
        foreach (var never in new[] { "00", "01", "29", "30", "40", "60", "62", "64", "72" })
        {
            Assert.Equal(0, (await setup.Availability(never)).GetArrayLength());
        }

        var result = await setup.Executed(Key(await setup.Prepare("78")), "IHKA");
        Assert.Equal("verified", Outcome(result));
        Assert.Equal("IHKA", (await setup.Service.Get("/api/milestones")).GetProperty("firstClear").GetProperty("module").GetString());
        Assert.Equal("disponible", await Reason("12"));
        Assert.Equal("verified", Outcome(await setup.Executed(Key(await setup.Prepare()))));
        Assert.Equal(2, setup.Writes);
    }

    /// <summary>Sin ninguna avería en los módulos de confort no hay con qué probar antes: se avisa y se pide aceptarlo.</summary>
    [Fact]
    public async Task Si_ninguno_de_confort_tiene_averias_empezar_por_el_motor_se_acepta_aparte()
    {
        await using var setup = await ClearSetup.Start(simulate: false);
        await setup.Qualify();

        var prepared = await setup.Prepare();
        Assert.Contains(prepared.GetProperty("confirmations").EnumerateArray(), c => c.GetProperty("id").GetString() == "first");
        var without = await setup.Execute(Key(prepared));
        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(0, setup.Writes);

        var accepted = await setup.Execute(Key(prepared), confirmations: ["ignition", "parked", "charger", "first"]);
        Assert.Contains("verified", await accepted.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain((await setup.Prepare()).GetProperty("confirmations").EnumerateArray(),
            c => c.GetProperty("id").GetString() == "first");
    }

    /// <summary>
    /// Regresión: el motor parado, la velocidad y la tensión se comprobaban con las tablas de una DDE que nadie había
    /// revisado.
    /// </summary>
    [Fact]
    public async Task Con_las_tablas_de_la_DDE_sin_comprobar_no_se_borra_ni_en_otro_modulo()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x78).Faults.Add(new SimulatedFault(0x9C48, 0x24));
        await using var setup = await ClearSetup.Start(simulate: false, car: car, documented: ["ihka87"]);
        await setup.Qualify();

        var reason = (await setup.Availability("78"))[0].GetProperty("reason").GetString();

        Assert.Contains("tablas de la DDE", reason, StringComparison.Ordinal);
        Assert.Contains("tablas de la DDE", await setup.Refused("78"), StringComparison.Ordinal);
        Assert.Equal(0, setup.Writes);
    }

    /// <summary>Con la política que viaja en el programa, las tablas inventadas nunca valen.</summary>
    [Fact]
    public async Task Con_unas_tablas_que_no_son_las_comprobadas_no_se_borra()
    {
        var car = DemoProfile.CreateCar();
        car.Ecu(0x78).Faults.Add(new SimulatedFault(0x9C48, 0x24));
        await using var setup = await ClearSetup.Start(simulate: false, car: car, documented: ["d71n47c0"]);
        await setup.Qualify();

        Assert.Contains("ihka87 no son las que se comprobaron", await setup.Refused("78"), StringComparison.Ordinal);
    }
}
