using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Sources;

/// <summary>Las peticiones del anexo E interpretadas con las tablas del perfil.</summary>
public sealed class DatabaseSource(GuardedBus bus) : IDiagnosisSource
{
    private ushort[] _defined = [];

    public SourceResult<IReadOnlyList<ModuleReply>> Discover()
    {
        var replies = bus.Broadcast(KwpRequests.Identification);
        if (replies is [{ Status: ExchangeStatus.NoResponse or ExchangeStatus.CableError } failure])
        {
            return Failure<IReadOnlyList<ModuleReply>>(failure);
        }

        var modules = new List<ModuleReply>();
        foreach (var module in replies.Where(r => r.Address != BmwFastFrame.FunctionalAddress).GroupBy(r => r.Address))
        {
            // Un módulo puede contestar dos veces. Si se contradice, no vale ninguna: se le preguntará a él solo.
            var answers = module.Where(r => r.IsOk).DistinctBy(r => Convert.ToHexString(r.Response!)).ToList();
            if (answers.Count <= 1)
            {
                var reply = answers.FirstOrDefault() ?? module.First();
                modules.Add(new ModuleReply(module.Key, Interpret(reply, d => Identification.Decode(d))));
            }
        }

        // Una respuesta ilegible puede esconder un módulo: el resultado lo dice.
        var garbled = replies.Any(r => r.Address == BmwFastFrame.FunctionalAddress);
        return new SourceResult<IReadOnlyList<ModuleReply>>(ResultStatus.Ok, modules)
        {
            Problem = garbled ? "Alguna respuesta a la búsqueda llegó dañada: puede faltar un módulo poco habitual." : null,
        };
    }

    public SourceResult<Identification> Identify(byte address, bool once = false) =>
        Interpret(bus.Read(address, KwpRequests.Identification, Options(once)), d => Identification.Decode(d));

    private static ExchangeOptions Options(bool once) => once ? ExchangeOptions.Unattended : ExchangeOptions.Read;

    public SourceResult<IReadOnlyList<FaultEntry>> ReadFaults(byte address) =>
        Interpret(bus.Read(address, KwpRequests.Faults), d => FaultList.DecodeFaults(d));

    public SourceResult<FaultDetail?> ReadFaultDetail(byte address, ushort code, VariantData? variant) =>
        Interpret(bus.Read(address, KwpRequests.FaultDetail(code)), data =>
        {
            var detail = variant is null ? null : FaultDetail.Decode(data, variant);
            return detail is null || detail.Code == code
                ? detail
                : throw new DecodeException($"El detalle es de la avería {detail.Code:X4}, no de la {code:X4}.");
        });

    public SourceResult<IReadOnlyList<FaultEntry>> ReadInfoMemory(byte address) =>
        Interpret(bus.Read(address, KwpRequests.InfoMemory), d => FaultList.DecodeInfoMemory(d));

    public SourceResult<IReadOnlyList<ServiceInterval>> ReadServiceIntervals(byte address) =>
        Interpret(bus.Read(address, KwpRequests.ServiceIntervals), d => ServiceInterval.Decode(d));

    public SourceResult<string> ReadVin() =>
        Interpret(bus.Read(KwpRequests.CasAddress, KwpRequests.Vin), d => Vin.Decode(d));

    public SourceResult<IReadOnlyList<LiveValue>> ReadEngineValues(
        IReadOnlyList<ParameterDefinition> parameters, bool define, bool once = false)
    {
        // La centralita solo recuerda la última lista definida y la respuesta no dice de qué es: si otra
        // lectura (el sondeo o un escaneo) la ha cambiado, hay que volver a definirla.
        var ids = parameters.Select(p => p.Id).ToArray();
        define = define || !ids.AsSpan().SequenceEqual(_defined);
        var request = define ? KwpRequests.LiveDefine(ids) : KwpRequests.LiveReread;
        var result = Interpret(bus.Read(KwpRequests.EngineAddress, request, Options(once)),
            d => LiveData.Decode(d, parameters));
        _defined = result.IsOk ? ids : [];
        return result;
    }

    public SourceResult<bool> ClearFaults(OperationGrant grant) =>
        Interpret(bus.Write(grant), data => data is [0x54, ..]
            ? true
            : throw new DecodeException("Respuesta no reconocida al borrado."));

    private static SourceResult<T> Interpret<T>(Exchange exchange, Func<byte[], T> decode)
    {
        if (!exchange.IsOk)
        {
            return Failure<T>(exchange);
        }

        try
        {
            return new SourceResult<T>(ResultStatus.Ok, decode(exchange.Response!)) { Raw = exchange.Response, Exchange = exchange };
        }
        catch (DecodeException e)
        {
            return new SourceResult<T>(ResultStatus.CommError, default)
            {
                Problem = e.Message,
                Raw = exchange.Response,
                Exchange = exchange,
            };
        }
    }

    private static SourceResult<T> Failure<T>(Exchange exchange) => Describe<T>(exchange) with { Exchange = exchange };

    private static SourceResult<T> Describe<T>(Exchange exchange) => exchange.Status switch
    {
        ExchangeStatus.Rejected => new SourceResult<T>(ResultStatus.Rejected, default)
        {
            Problem = NegativeResponses.Describe(exchange.NegativeResponseCode ?? 0),
            NegativeResponseCode = exchange.NegativeResponseCode,
            Raw = exchange.Response,
        },
        ExchangeStatus.NoResponse => new SourceResult<T>(ResultStatus.NoResponse, default)
        {
            Problem = "Sin respuesta.",
        },
        ExchangeStatus.StillBusy => new SourceResult<T>(ResultStatus.CommError, default)
        {
            Problem = "La centralita pidió tiempo y no llegó a contestar.",
        },
        ExchangeStatus.CableError => new SourceResult<T>(ResultStatus.CommError, default)
        {
            Problem = "El cable no responde.",
            CableFailure = true,
        },
        _ => new SourceResult<T>(ResultStatus.CommError, default) { Problem = "Comunicación defectuosa." },
    };
}
