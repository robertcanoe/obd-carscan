using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using static ObdCarScan.Diagnostics.Sources.ExchangeResults;

namespace ObdCarScan.Diagnostics.Sources;

/// <summary>
/// Un coche con adaptador OBD: el motor, por la norma OBD-II, y las demás centralitas por UDS como lo usa el grupo Volkswagen. No sabe
/// escribir nada.
/// </summary>
public sealed class ObdSource(GuardedBus bus) : IDiagnosisSource
{
    private const byte Engine = ObdRequests.EngineAddress;

    /// <summary>
    /// Los que se piden de uno en uno: su respuesta junto a otros no se entendió, o el motor no admite varios a la vez. Dura lo que la
    /// conexión.
    /// </summary>
    private readonly HashSet<byte> _alone = [];

    /// <summary>No hay una pregunta para todas: se busca el motor, y a las demás se les pregunta después una a una.</summary>
    public SourceResult<IReadOnlyList<ModuleReply>> Discover()
    {
        var engine = Identify(Engine);
        return engine.CableFailure
            ? engine.As<IReadOnlyList<ModuleReply>>()
            : new SourceResult<IReadOnlyList<ModuleReply>>(ResultStatus.Ok,
                engine.Status == ResultStatus.NoResponse ? [] : [new ModuleReply(Engine, engine)]);
    }

    /// <param name="once">
    /// Sin repetir la petición si no contesta. Al motor, además, solo se le pregunta qué valores tiene: es lo que hace falta para saber
    /// si el coche está parado.
    /// </param>
    public SourceResult<Identification> Identify(byte address, bool once = false) =>
        address == Engine ? IdentifyEngine(once) : IdentifyModule(address, once);

    private SourceResult<Identification> IdentifyEngine(bool once)
    {
        var values = new List<byte>();
        var raw = new List<byte>();
        byte page = 0;
        for (var more = true; more; page += 0x20)
        {
            var asked = page;
            var next = false;
            var answer = Interpret(bus.Read(Engine, ObdRequests.Supported(asked), Options(once)),
                d => ObdData.Supported(d, asked, out next));
            if (!answer.IsOk)
            {
                if (asked == 0 || answer.CableFailure)
                {
                    return answer.As<Identification>() with { Exchange = answer.Exchange };
                }

                break;
            }

            // La lista de los siguientes no es un valor.
            values.AddRange(answer.Value!.Where(p => !ObdRequests.IsPage(p)));
            raw.AddRange(answer.Raw!);
            more = next;
        }

        var identification = Identification.Obd(null, []) with { Values = Convert.ToHexString([.. values]) };
        return once
            ? new SourceResult<Identification>(ResultStatus.Ok, identification) { Raw = [.. raw] }
            : Describe(Engine, identification, raw);
    }

    private SourceResult<Identification> IdentifyModule(byte address, bool once)
    {
        var part = Interpret(bus.Read(address, ObdRequests.PartNumber, Options(once)), d => ObdData.UdsText(d, 0x87));
        // Decir que no también es contestar: la centralita está, aunque no diga su pieza.
        return part.Status is ResultStatus.Ok or ResultStatus.Rejected
            ? Describe(address, Identification.Obd(part.Value, []), [.. part.Raw ?? []], known: true)
            : part.As<Identification>() with { Exchange = part.Exchange };
    }

    /// <summary>Lo que dice de sí misma. Que no dé algo de esto no es un fallo.</summary>
    /// <param name="known">Su número de pieza ya se le ha pedido.</param>
    private SourceResult<Identification> Describe(byte address, Identification identification, List<byte> raw, bool known = false)
    {
        string? Ask(byte[] request, out SourceResult<string> result)
        {
            result = Interpret(bus.Read(address, request, ExchangeOptions.Unattended), d => ObdData.UdsText(d, request[2]));
            raw.AddRange(result.IsOk ? result.Raw! : []);
            return string.IsNullOrEmpty(result.Value) ? null : result.Value;
        }

        SourceResult<string> last;
        if (!known)
        {
            identification = identification with { PartNumber = Ask(ObdRequests.PartNumber, out last) };
            if (last.CableFailure)
            {
                return last.As<Identification>();
            }
        }

        var software = Ask(ObdRequests.SoftwareVersion, out last);
        if (last.CableFailure)
        {
            return last.As<Identification>();
        }

        var name = Ask(ObdRequests.SystemName, out last);
        return last.CableFailure
            ? last.As<Identification>()
            : new SourceResult<Identification>(ResultStatus.Ok,
                identification with { SoftwareVersions = software is null ? [] : [software], Name = name })
            {
                Raw = [.. raw],
            };
    }

    public SourceResult<IReadOnlyList<FaultEntry>> ReadFaults(byte address) => address == Engine
        ? ReadEngineFaults()
        : Interpret(bus.Read(address, ObdRequests.ModuleFaults), d => FaultList.DecodeUdsFaults(d, DiagnosticProtocol.Vag));

    /// <remarks>
    /// Son tres listas. Sin la de confirmadas no se sabe nada; si falla la de pendientes, se dice; las permanentes no las dan todos los
    /// coches.
    /// </remarks>
    private SourceResult<IReadOnlyList<FaultEntry>> ReadEngineFaults()
    {
        SourceResult<IReadOnlyList<int>> List(byte[] request) =>
            Interpret(bus.Read(Engine, request), d => ObdData.Codes(d, request[0]));

        var stored = List(ObdRequests.StoredFaults);
        if (!stored.IsOk)
        {
            return stored.As<IReadOnlyList<FaultEntry>>() with { Exchange = stored.Exchange };
        }

        var pending = List(ObdRequests.PendingFaults);
        if (pending.CableFailure)
        {
            return pending.As<IReadOnlyList<FaultEntry>>();
        }

        var permanent = List(ObdRequests.PermanentFaults);
        if (permanent.CableFailure)
        {
            return permanent.As<IReadOnlyList<FaultEntry>>();
        }

        var statuses = new Dictionary<int, byte>();
        var order = new List<int>();
        void Add(IReadOnlyList<int>? codes, byte bit)
        {
            foreach (var code in codes ?? [])
            {
                if (!statuses.TryAdd(code, bit))
                {
                    statuses[code] |= bit;
                }
                else
                {
                    order.Add(code);
                }
            }
        }

        Add(stored.Value, FaultStatus.ObdConfirmed);
        Add(pending.Value, FaultStatus.ObdPending);
        Add(permanent.Value, FaultStatus.ObdPermanent);
        return new SourceResult<IReadOnlyList<FaultEntry>>(ResultStatus.Ok,
            [.. order.Select(c => new FaultEntry(c, new FaultStatus(statuses[c], DiagnosticProtocol.Obd)))])
        {
            Problem = pending.IsOk ? null : "No se han podido leer las averías pendientes de confirmar: puede haber alguna más.",
            Raw = [.. stored.Raw!, .. pending.Raw ?? [], .. permanent.Raw ?? []],
        };
    }

    public SourceResult<FaultDetail?> ReadFaultDetail(byte address, int code, VariantData? variant)
    {
        if (address == Engine)
        {
            return ReadFreezeFrame(code);
        }

        var result = Interpret(bus.Read(address, ObdRequests.FaultCounters(code)), d => VagFaultDetail.Decode(code, d));
        // Que no dé más datos no es un fallo: muchas centralitas no los guardan.
        return result.Status == ResultStatus.Rejected
            ? new SourceResult<FaultDetail?>(ResultStatus.Ok, null)
            : result.IsOk
                ? result with { Problem = result.Value is null ? VagFaultDetail.UnknownShape : VagFaultDetail.Caution }
                : result;
    }

    /// <summary>El motor guarda los datos del momento de una sola avería: lo primero es preguntarle de cuál.</summary>
    private SourceResult<FaultDetail?> ReadFreezeFrame(int code)
    {
        static SourceResult<FaultDetail?> Nothing(string why) => new(ResultStatus.Ok, null) { Problem = why };

        var owner = AskFreezeFrame(0x02);
        if (owner.Status is ResultStatus.Rejected or ResultStatus.NoResponse)
        {
            return Nothing("El motor no ha guardado los datos del momento.");
        }

        if (!owner.IsOk)
        {
            return owner.As<FaultDetail?>();
        }

        if (owner.Value is not [var high, var low, ..])
        {
            return Nothing("El motor no dice de qué avería son los datos que guarda.");
        }

        var saved = (high << 8) | low;
        if (saved != code)
        {
            return Nothing(saved == 0
                ? "El motor no ha guardado los datos del momento."
                : $"El motor solo guarda los datos del momento de una avería, y los que tiene son de {ObdCode.Format(saved)}.");
        }

        var available = AvailableInFreezeFrame(out var failure);
        if (failure is not null)
        {
            return failure;
        }

        var raw = new List<byte>(owner.Raw!);
        var values = new List<EnvironmentValue>();
        foreach (var pid in ObdValues.FreezeFrame.Where(available.Contains))
        {
            var answer = AskFreezeFrame(pid);
            if (answer.CableFailure)
            {
                return answer.As<FaultDetail?>();
            }

            if (answer.IsOk)
            {
                raw.AddRange(answer.Raw!);
                values.AddRange(ObdValues.All
                    .Where(p => ObdValues.Pid(p) == pid && answer.Value!.Length >= p.Position + p.Size)
                    .Select(p => ObdData.Value(p, answer.Value))
                    .OfType<LiveValue>()
                    .Select(v => new EnvironmentValue(pid, v.Parameter.Description, v.Parameter.Unit, v.Raw, Readable(v), null)));
            }
        }

        return new SourceResult<FaultDetail?>(ResultStatus.Ok, new FaultDetail(
            code, new FaultStatus(FaultStatus.ObdConfirmed, DiagnosticProtocol.Obd), null, null, null, null,
            [new FaultRecord(null, values)]))
        {
            Raw = [.. raw],
        };
    }

    /// <summary>Sin los decimales que solo salen de la escala: 74,1 % y no 74,118 %.</summary>
    private static double Readable(LiveValue value) => Math.Round(value.Value, value.Parameter.Unit is null or "V" ? 2 : 1);

    private SourceResult<byte[]> AskFreezeFrame(byte pid) =>
        Interpret(bus.Read(Engine, ObdRequests.FreezeFrame(pid)), d => ObdData.FreezeFrame(d, pid));

    /// <summary>Qué datos guardó, con el mismo mapa de bits que los valores en vivo.</summary>
    private HashSet<byte> AvailableInFreezeFrame(out SourceResult<FaultDetail?>? failure)
    {
        failure = null;
        var available = new HashSet<byte>();
        byte page = 0;
        for (var more = true; more && page <= 0x40; page += 0x20)
        {
            var map = AskFreezeFrame(page);
            if (map.CableFailure)
            {
                failure = map.As<FaultDetail?>();
                break;
            }

            if (map.Value is not { Length: >= 4 } bits)
            {
                break;
            }

            available.UnionWith(ObdData.Supported([0x41, page, .. bits.AsSpan(0, 4)], page, out more));
        }

        return available;
    }

    public SourceResult<IReadOnlyList<FaultEntry>> ReadInfoMemory(byte address) =>
        new(ResultStatus.NotRequested, null) { Problem = "Este coche no tiene una memoria de información que se sepa leer." };

    public SourceResult<IReadOnlyList<ServiceInterval>> ReadServiceIntervals(byte address) =>
        new(ResultStatus.NotRequested, null) { Problem = "En este coche no se leen: no se conoce el formato." };

    public SourceResult<string> ReadVin() => Interpret(bus.Read(Engine, ObdRequests.Vin), d =>
    {
        var vin = ObdData.Text(d, 0x02);
        return vin.Length == 17 && vin.All(char.IsAsciiLetterOrDigit)
            ? vin
            : throw new DecodeException("Respuesta no reconocida como número de bastidor.");
    });

    /// <summary>La pregunta más corta que se le puede hacer al motor, que contesta siempre lo mismo: para medir el adaptador.</summary>
    public SourceResult<bool> Ping() => Interpret(
        bus.Read(Engine, ObdRequests.Supported(0), ExchangeOptions.Unattended), d => ObdData.Supported(d, 0, out _).Count > 0);

    /// <summary>Una respuesta larga, en varias tramas y siempre igual: para medir el adaptador.</summary>
    public SourceResult<bool> ReadCalibration() => Interpret(
        bus.Read(Engine, ObdRequests.Calibration, ExchangeOptions.Unattended), d => ObdData.Text(d, 0x04).Length > 0);

    /// <remarks>
    /// De seis en seis, que es lo que admite la norma en una petición. Los que ese motor no dé se saltan; sin ninguno, el resultado es
    /// un rechazo.
    /// </remarks>
    public SourceResult<IReadOnlyList<LiveValue>> ReadEngineValues(
        IReadOnlyList<ParameterDefinition> parameters, bool define, bool once = false)
    {
        var wanted = parameters.Select(ObdValues.Pid).Distinct().ToList();
        var read = new Dictionary<byte, byte[]>();
        SourceResult<IReadOnlyDictionary<byte, byte[]>>? rejected = null;
        Exchange? last = null;
        var requests = new Queue<byte[]>([
            .. wanted.Where(p => !_alone.Contains(p)).Chunk(ObdRequests.MaxValues),
            .. wanted.Where(_alone.Contains).Select(p => new[] { p }),
        ]);
        while (requests.TryDequeue(out var pids))
        {
            var exchange = bus.Read(Engine, ObdRequests.Values(pids), Options(once));
            // De uno solo no hace falta saber cuánto ocupa: es todo lo que viene.
            var result = Interpret(exchange, d => pids is [var only]
                ? new Dictionary<byte, byte[]> { [only] = d is [0x41, var pid, ..] && pid == only
                    ? d[2..]
                    : throw new DecodeException("Respuesta no reconocida como valor en vivo.") }
                : ObdData.Values(d, pids));
            if (result.IsOk)
            {
                last = exchange;
                foreach (var (pid, bytes) in result.Value!)
                {
                    read[pid] = bytes;
                }

                continue;
            }

            // Contestó, pero no a todos juntos: se le piden uno a uno, ahora y en adelante.
            if (pids.Length > 1 && (result.Status == ResultStatus.Rejected || (exchange.IsOk && result.Status == ResultStatus.CommError)))
            {
                _alone.UnionWith(pids);
                foreach (var pid in pids)
                {
                    requests.Enqueue([pid]);
                }

                continue;
            }

            if (result.Status != ResultStatus.Rejected)
            {
                return result.As<IReadOnlyList<LiveValue>>() with { Exchange = exchange };
            }

            rejected = result with { Exchange = exchange };
        }

        var values = parameters
            .Where(p => read.TryGetValue(ObdValues.Pid(p), out var bytes) && bytes.Length >= p.Position + p.Size)
            .Select(p => ObdData.Value(p, read[ObdValues.Pid(p)]))
            .OfType<LiveValue>()
            .ToList();
        return values.Count > 0
            ? new SourceResult<IReadOnlyList<LiveValue>>(ResultStatus.Ok, values) { Exchange = last }
            : new SourceResult<IReadOnlyList<LiveValue>>(ResultStatus.Rejected, null)
            {
                Problem = "El motor no tiene ninguno de esos valores.",
                NegativeResponseCode = rejected?.NegativeResponseCode,
                Exchange = rejected?.Exchange,
            };
    }

    public SourceResult<bool> ClearFaults(OperationGrant grant) =>
        throw new WriteBlockedException("En este coche la aplicación solo sabe leer.");
}
