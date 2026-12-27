using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Engine;
using ObdCarScan.Service;
using ObdCarScan.Service.Operations;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Policy;

/// <summary>
/// La aplicación es de solo lectura, se intente escribir desde donde se intente: el puerto, el bus, el servicio, la API, los
/// datos guardados o las opciones de arranque. Las pruebas del código de borrado usan un cierre abierto que en el programa no
/// existe; estas, el del programa.
/// </summary>
public sealed class ReadOnlyTests
{
    private static readonly VariantData Engine = DemoProfile.Variant("d71n47c0");

    // --- El cierre.

    [Fact]
    public void En_el_programa_solo_existe_un_cierre_y_esta_echado()
    {
        const BindingFlags everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var type = typeof(WriteLock);

        Assert.False(WriteLock.Closed.IsOpen);
        Assert.All(type.GetConstructors(everything), c => Assert.True(c.IsPrivate || c.IsStatic));
        Assert.All(type.GetProperties(everything), p => Assert.False(p.CanWrite, p.Name));
        Assert.All(type.GetFields(everything), f => Assert.True(f.IsPrivate && (f.IsInitOnly || f.IsLiteral) || f.IsLiteral, f.Name));

        // Nadie más, en ninguno de los ensamblados que se entregan, ofrece otro.
        var sources = new[] { type.Assembly, typeof(EdiabasBus).Assembly, typeof(ServiceHost).Assembly, typeof(SimulatedCable).Assembly }
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMembers(everything | BindingFlags.DeclaredOnly))
            .Where(m => m switch
            {
                MethodInfo method => method.ReturnType == type,
                PropertyInfo property => property.PropertyType == type,
                FieldInfo field => field.FieldType == type && field.IsStatic,
                _ => false,
            })
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .Order();
        Assert.Equal(["WriteLock.<Closed>k__BackingField", "WriteLock.Closed", "WriteLock.get_Closed"], sources);
    }

    [Fact]
    public void El_puerto_serie_de_verdad_no_admite_otro_cierre()
    {
        var open = typeof(EdiabasBus).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(m => m.Name == nameof(EdiabasBus.OpenSerial));

        Assert.Equal(typeof(string), Assert.Single(Assert.Single(open).GetParameters()).ParameterType);
    }

    // --- El último punto antes del cable.

    /// <summary>Servicios que borran, escriben, accionan, reprograman o cambian de modo en KWP2000 y UDS.</summary>
    [Theory]
    [InlineData("14 FF FF")]
    [InlineData("14 4A 5E")]
    [InlineData("14 00 00")]
    [InlineData("10 85")]
    [InlineData("10 03")]
    [InlineData("11 01")]
    [InlineData("27 01")]
    [InlineData("28 01")]
    [InlineData("29 01")]
    [InlineData("2E 10 10 57 42 41")]
    [InlineData("2F 03 01")]
    [InlineData("30 01 07 01")]
    [InlineData("31 01 0F")]
    [InlineData("31 BA")]
    [InlineData("32 01")]
    [InlineData("34 00 00 00")]
    [InlineData("36 01 00")]
    [InlineData("37")]
    [InlineData("3B 90 00")]
    [InlineData("3D 00 00 01 FF")]
    [InlineData("85 01")]
    [InlineData("2C 02 01")]
    [InlineData("2C 10 01")]
    [InlineData("22 10 02")]
    [InlineData("1A 90")]
    [InlineData("18 02 FF")]
    [InlineData("1A 80 00")]
    [InlineData("")]
    public void Nada_que_no_sea_una_lectura_conocida_llega_al_cable(string hex)
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        using var bus = EdiabasBus.OpenVirtual(cable);
        var request = Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

        Assert.Throws<WriteBlockedException>(() => bus.Send(0x12, request, ExchangeOptions.Write));
        Assert.Throws<WriteBlockedException>(() => bus.Send(0x12, request, ExchangeOptions.Read));
        Assert.Throws<WriteBlockedException>(() => bus.SendFunctional(request, ExchangeOptions.Functional));
        Assert.Empty(cable.Requests);
    }

    [Theory]
    [InlineData("e90")]
    [InlineData("f31")]
    public void Ni_por_azar_sale_algo_que_no_sea_una_lectura(string car)
    {
        var model = CarModel.Find(car)!;
        var cable = new SimulatedCable(DemoProfile.CreateCar(model));
        using var bus = EdiabasBus.OpenVirtual(cable);
        var random = new Random(20261222);
        byte[][] reads = model == CarModel.F31
            ?
            [
                UdsRequests.Identification, UdsRequests.Faults, UdsRequests.InfoMemory, UdsRequests.Vin, UdsRequests.Assembly,
                UdsRequests.FaultSnapshot(0x242000), UdsRequests.FaultCounters(0x242000), UdsRequests.Value(0x5955),
            ]
            :
            [
                KwpRequests.Identification, KwpRequests.Faults, KwpRequests.InfoMemory, KwpRequests.ServiceIntervals, KwpRequests.Vin,
                KwpRequests.FaultDetail(0x4A5E), KwpRequests.LiveReread, KwpRequests.LiveDefine([0x000D, 0x0424]),
            ];
        Assert.All(reads, r => Assert.Equal(OperationClass.Read, HardLimits.Shape(r)));
        var blocked = 0;
        for (var i = 0; i < 60_000; i++)
        {
            byte[] request;
            if (i % 2 == 0)
            {
                request = new byte[random.Next(0, 60)];
                random.NextBytes(request);
            }
            else
            {
                // Una lectura con un solo bit cambiado, o con un byte de más o de menos.
                request = [.. reads[random.Next(reads.Length)]];
                request[random.Next(request.Length)] ^= (byte)(1 << random.Next(8));
                request = random.Next(4) switch { 0 => [.. request, 0x00], 1 => request[..^1], _ => request };
            }

            if (HardLimits.Shape(request) == OperationClass.Read)
            {
                continue;
            }

            Assert.Throws<WriteBlockedException>(() => bus.Send((byte)random.Next(256), request, ExchangeOptions.Write));
            blocked++;
        }

        Assert.True(blocked > 40_000, $"Solo se han probado {blocked}");
        Assert.Empty(cable.Requests);
    }

    [Fact]
    public void Las_lecturas_siguen_pasando()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        using var bus = EdiabasBus.OpenVirtual(cable);

        Assert.True(bus.Send(0x12, KwpRequests.Identification, ExchangeOptions.Read).IsOk);
        Assert.True(bus.Send(0x12, KwpRequests.Faults, ExchangeOptions.Read).IsOk);
        Assert.Equal(16, bus.SendFunctional(KwpRequests.Identification, ExchangeOptions.Functional).Count);
    }

    // --- El bus de la aplicación, con una autorización en regla.

    [Fact]
    public void Una_autorizacion_en_regla_tampoco_escribe()
    {
        var cable = new SimulatedCable(DemoProfile.CreateCar());
        var policy = new OperationPolicy(PolicyDocument.LoadEmbedded() with
        {
            DocumentedVariants = new Dictionary<string, string> { [Engine.Sgbd] = Engine.Fingerprint },
        });
        var log = new Denials();
        // Aunque el puerto de debajo dejara escribir, este no.
        using var bus = EdiabasBus.OpenVirtual(cable, OpenWrites.Lock);
        var guarded = new GuardedBus(bus, policy, _ => Engine, log, Parked.Yes, WriteLock.Closed);
        var grant = policy.TryGrant(0x12, KwpRequests.ClearFaults, Engine, DateTimeOffset.UtcNow, out var decision)!;
        Assert.True(decision.Allowed);

        Assert.Throws<WriteBlockedException>(() => guarded.Write(grant));

        Assert.Empty(cable.Requests);
        Assert.Equal(WriteLock.Reason, Assert.Single(log.Reasons));
    }

    // --- El servicio y la API, con un coche en el que todo lo demás está declarado y en regla.

    [Fact]
    public async Task Con_todo_declarado_y_en_regla_se_rechaza_igual_desde_el_servicio_y_desde_la_API()
    {
        await using var setup = await ClearSetup.Start(simulate: false, locked: true);
        await setup.Qualify();
        Assert.True((await setup.Service.Get("/api/milestones")).GetProperty("hito2Passed").GetBoolean());
        Assert.True((await setup.Service.Get("/api/milestones")).GetProperty("charger").GetBoolean());

        // Desde dentro.
        var operations = setup.Service.Service<OperationService>();
        await Assert.ThrowsAsync<WriteBlockedException>(() => operations.Prepare(OperationService.ClearFaults, 0x12));
        await Assert.ThrowsAsync<WriteBlockedException>(() => operations.Execute(new ExecuteRequest("clave", ["ignition"], "DDE")));
        Assert.Empty(operations.Available(0x12));
        var session = setup.Service.Service<DiagnosisSession>();
        var policy = setup.Service.Service<OperationPolicy>();
        var grant = policy.TryGrant(0x12, KwpRequests.ClearFaults, session.VariantAt(0x12), DateTimeOffset.UtcNow, out _)!;
        Assert.Throws<WriteBlockedException>(() => session.Source!.ClearFaults(grant));

        // Desde la API, en todas las direcciones.
        for (var address = 0; address < 256; address++)
        {
            var module = address.ToString("X2", System.Globalization.CultureInfo.InvariantCulture);
            await Refused(setup, "prepare", new { operation = "clear-faults", module });
        }

        await Refused(setup, "execute", new { key = "x", confirmations = new[] { "ignition", "parked", "charger" }, typedName = "DDE" });
        Assert.Equal(0, (await setup.Availability("12")).GetArrayLength());

        Assert.Equal(0, setup.Writes);
        Assert.All(setup.Cable.Requests, r => Assert.Equal(OperationClass.Read, HardLimits.Shape(r.Data)));
        // Cada intento queda anotado.
        Assert.Contains("escritura bloqueada: solo lectura", (await setup.Service.Get("/api/audit")).GetRawText(), StringComparison.Ordinal);
        Assert.True((await setup.Service.Get("/api/session")).GetProperty("readOnly").GetBoolean());
    }

    [Fact]
    public async Task En_el_simulador_tampoco_se_escribe()
    {
        await using var setup = await ClearSetup.Start(simulate: true, locked: true);

        await Refused(setup, "prepare", new { operation = "clear-faults", module = "78" });

        Assert.Equal(0, (await setup.Availability("78")).GetArrayLength());
        Assert.Equal(0, setup.Writes);
    }

    [Fact]
    public async Task Lo_guardado_por_una_version_que_si_escribia_no_abre_nada()
    {
        var data = Directory.CreateTempSubdirectory("obd-carscan-antes-").FullName;
        await using (var before = await ClearSetup.Start(simulate: false, configure: o => o with { DataDirectory = data }))
        {
            before.Service.KeepData = true;
            await before.Qualify();
            // Con el cierre abierto, aquí se ofrecía el borrado.
            Assert.Equal("clear-faults", (await before.Availability("78"))[0].GetProperty("id").GetString());
        }

        await using (var after = await ClearSetup.Start(
            simulate: false, locked: true, configure: o => o with { DataDirectory = data }))
        {
            Assert.True((await after.Service.Get("/api/milestones")).GetProperty("hito2Passed").GetBoolean());

            await Refused(after, "prepare", new { operation = "clear-faults", module = "78" });
            Assert.Equal(0, after.Writes);
        }

        Directory.Delete(data, recursive: true);
    }

    // --- Las opciones.

    [Theory]
    [InlineData("--write")]
    [InlineData("--writes")]
    [InlineData("--allow-writes")]
    [InlineData("--unlock")]
    [InlineData("--no-read-only")]
    [InlineData("--escribir")]
    [InlineData("--expert")]
    public void No_hay_ninguna_opcion_de_arranque_para_escribir(string option) =>
        Assert.Throws<ArgumentException>(() => ServiceOptions.Parse([option]));

    [Fact]
    public async Task Ni_las_variables_de_entorno_ni_los_argumentos_del_anfitrion_lo_abren()
    {
        string[] names =
        [
            "WRITES", "WriteLock__IsOpen", "ASPNETCORE_WriteLock__IsOpen", "DOTNET_WriteLock__IsOpen", "OBDCARSCAN_WRITES", "ReadOnly",
            "ASPNETCORE_ReadOnly",
        ];
        foreach (var name in names)
        {
            Environment.SetEnvironmentVariable(name, name.Contains("ReadOnly", StringComparison.Ordinal) ? "false" : "true");
        }

        try
        {
            await using var setup = await ClearSetup.Start(locked: true);
            await Refused(setup, "prepare", new { operation = "clear-faults", module = "78" });
        }
        finally
        {
            foreach (var name in names)
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }
    }

    [Fact]
    public void El_programa_no_pide_otro_cierre_al_montar_el_servicio()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "service/src/Service/Program.cs")))
        {
            folder = folder.Parent;
        }

        Assert.NotNull(folder);
        foreach (var file in new[] { "Program.cs", "Launch/Launcher.cs" })
        {
            var program = File.ReadAllText(Path.Combine(folder.FullName, "service/src/Service", file));
            Assert.DoesNotContain("writes", program, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("WriteLock", program, StringComparison.Ordinal);
        }
    }

    private static async Task Refused(ClearSetup setup, string step, object body)
    {
        var response = await setup.Send(HttpMethod.Post, $"/api/operations/{step}", body);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(WriteLock.Reason, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    private sealed class Denials : IExchangeLog
    {
        public List<string> Reasons { get; } = [];

        public void Exchanged(Exchange exchange, Addressing addressing)
        {
        }

        public void Denied(byte address, ReadOnlyMemory<byte> request, string reason) => Reasons.Add(reason);
    }
}
