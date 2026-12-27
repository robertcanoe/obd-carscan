using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using static ObdCarScan.Diagnostics.Sources.ExchangeResults;

namespace ObdCarScan.Diagnostics.Sources;

/// <summary>Un serie F: lecturas UDS interpretadas con las tablas del perfil. No sabe escribir nada.</summary>
public sealed class UdsSource(GuardedBus bus) : IDiagnosisSource
{
    /// <summary>Lo que esta DDE ha dicho que no tiene: no se le vuelve a pedir mientras dure la conexión.</summary>
    private readonly HashSet<ushort> _unavailable = [];

    public SourceResult<IReadOnlyList<ModuleReply>> Discover() =>
        Replies(bus.Broadcast(UdsRequests.Identification), d => Identification.DecodeUds(d));

    public SourceResult<Identification> Identify(byte address, bool once = false) =>
        Interpret(bus.Read(address, UdsRequests.Identification, Options(once)), d => Identification.DecodeUds(d));

    public SourceResult<IReadOnlyList<FaultEntry>> ReadFaults(byte address) =>
        Interpret(bus.Read(address, UdsRequests.Faults), d => FaultList.DecodeUdsFaults(d));

    /// <remarks>
    /// Son dos preguntas: lo que se guardó al producirse la avería y sus contadores. Si la centralita solo contesta a una, vale con
    /// esa.
    /// </remarks>
    public SourceResult<FaultDetail?> ReadFaultDetail(byte address, int code, VariantData? variant)
    {
        var snapshot = bus.Read(address, UdsRequests.FaultSnapshot(code));
        if (snapshot.Status == ExchangeStatus.CableError)
        {
            return Failure<FaultDetail?>(snapshot);
        }

        var counters = bus.Read(address, UdsRequests.FaultCounters(code));
        if (counters.Status == ExchangeStatus.CableError || (!snapshot.IsOk && !counters.IsOk))
        {
            return Failure<FaultDetail?>(counters.Status == ExchangeStatus.CableError ? counters : snapshot);
        }

        byte[] raw = [.. snapshot.IsOk ? snapshot.Response! : [], .. counters.IsOk ? counters.Response! : []];
        try
        {
            return new SourceResult<FaultDetail?>(ResultStatus.Ok, variant is null
                ? null
                : UdsFaultDetail.Decode(code, snapshot.IsOk ? snapshot.Response : null,
                    counters.IsOk ? counters.Response : null, variant))
            {
                Raw = raw,
            };
        }
        catch (DecodeException e)
        {
            return new SourceResult<FaultDetail?>(ResultStatus.CommError, null) { Problem = e.Message, Raw = raw };
        }
    }

    public SourceResult<IReadOnlyList<FaultEntry>> ReadInfoMemory(byte address) =>
        Interpret(bus.Read(address, UdsRequests.InfoMemory), d => FaultList.DecodeUdsInfoMemory(d));

    /// <summary>BMW cambió el formato en la serie F y no hay con qué comprobar cómo se interpreta: no se piden.</summary>
    public SourceResult<IReadOnlyList<ServiceInterval>> ReadServiceIntervals(byte address) =>
        new(ResultStatus.NotRequested, null)
        {
            Problem = "En este coche no se leen: no se conoce con certeza el formato de BMW.",
        };

    public SourceResult<string> ReadVin() =>
        Interpret(bus.Read(UdsRequests.GatewayAddress, UdsRequests.Vin), d => Vin.DecodeUds(d));

    /// <summary>La respuesta más larga que da la DDE, siempre igual: para medir el cable.</summary>
    public SourceResult<bool> ReadAssembly() => Interpret(
        bus.Read(KwpRequests.EngineAddress, UdsRequests.Assembly, ExchangeOptions.Unattended),
        d => d is [0x62, 0xF1, 0x01, _, _, ..] ? true : throw new DecodeException("Respuesta no reconocida."));

    /// <remarks>
    /// Uno por uno: es una lectura y nada más, sin definir listas en la centralita. Los que su programa no tenga se saltan; sin
    /// ninguno, el resultado es el rechazo.
    /// </remarks>
    public SourceResult<IReadOnlyList<LiveValue>> ReadEngineValues(
        IReadOnlyList<ParameterDefinition> parameters, bool define, bool once = false)
    {
        var values = new List<LiveValue>(parameters.Count);
        SourceResult<IReadOnlyList<LiveValue>>? rejected = null;
        Exchange? last = null;
        foreach (var parameter in parameters.Where(p => !_unavailable.Contains(p.Id)))
        {
            var result = Interpret(bus.Read(KwpRequests.EngineAddress, UdsRequests.Value(parameter.Id), Options(once)),
                d => LiveData.DecodeUds(d, parameter));
            switch (result.Status)
            {
                case ResultStatus.Ok:
                    values.Add(result.Value!);
                    last = result.Exchange;
                    break;
                // 31: ese identificador no existe aquí. Lo demás (ocupada, condiciones) puede cambiar.
                case ResultStatus.Rejected:
                    if (result.NegativeResponseCode == 0x31)
                    {
                        _unavailable.Add(parameter.Id);
                    }

                    rejected = result.As<IReadOnlyList<LiveValue>>() with { Exchange = result.Exchange };
                    break;
                default:
                    return result.As<IReadOnlyList<LiveValue>>() with { Exchange = result.Exchange };
            }
        }

        return values.Count == 0
            ? rejected ?? new SourceResult<IReadOnlyList<LiveValue>>(ResultStatus.Rejected, null)
            {
                Problem = "La DDE no tiene ninguno de esos valores.",
            }
            // De una sola petición se guarda el intercambio: lo usa la comprobación del cable.
            : new SourceResult<IReadOnlyList<LiveValue>>(ResultStatus.Ok, values)
            {
                Exchange = parameters.Count == 1 ? last : null,
            };
    }

    public SourceResult<bool> ClearFaults(OperationGrant grant) =>
        throw new WriteBlockedException("En un serie F la aplicación solo sabe leer.");
}
