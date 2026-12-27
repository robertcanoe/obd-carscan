using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using static ObdCarScan.Diagnostics.Sources.ExchangeResults;

namespace ObdCarScan.Diagnostics.Sources;

/// <summary>Un serie E: peticiones KWP2000 (anexo E) interpretadas con las tablas del perfil.</summary>
public sealed class KwpSource(GuardedBus bus) : IDiagnosisSource
{
    private ushort[] _defined = [];

    public SourceResult<IReadOnlyList<ModuleReply>> Discover() =>
        Replies(bus.Broadcast(KwpRequests.Identification), d => Identification.Decode(d));

    public SourceResult<Identification> Identify(byte address, bool once = false) =>
        Interpret(bus.Read(address, KwpRequests.Identification, Options(once)), d => Identification.Decode(d));

    public SourceResult<IReadOnlyList<FaultEntry>> ReadFaults(byte address) =>
        Interpret(bus.Read(address, KwpRequests.Faults), d => FaultList.DecodeFaults(d));

    public SourceResult<FaultDetail?> ReadFaultDetail(byte address, int code, VariantData? variant) =>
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
}
