using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Sources;

/// <summary>Los cinco estados de la sección 6.5: un error nunca es una lista vacía.</summary>
public enum ResultStatus
{
    Ok,
    Rejected,
    NoResponse,
    CommError,
    NotInstalled,
    /// <summary>No se ha pedido: BMW no lo documenta para esa variante, o la variante no se reconoce.</summary>
    NotRequested,
}

public sealed record SourceResult<T>(ResultStatus Status, T? Value)
{
    /// <summary>Explicación para el usuario cuando <see cref="Status"/> no es <see cref="ResultStatus.Ok"/>.</summary>
    public string? Problem { get; init; }

    public byte? NegativeResponseCode { get; init; }

    /// <summary>Datos recibidos sin interpretar.</summary>
    public byte[]? Raw { get; init; }

    /// <summary>El fallo es del cable o del puerto, no de la centralita.</summary>
    public bool CableFailure { get; init; }

    /// <summary>Lo que pasó por el cable, para quien mide el propio cable. Null si salió de más de una petición.</summary>
    public Exchange? Exchange { get; init; }

    public bool IsOk => Status == ResultStatus.Ok;

    public SourceResult<TOther> As<TOther>() => new(Status, default)
    {
        Problem = Problem,
        NegativeResponseCode = NegativeResponseCode,
        Raw = Raw,
        CableFailure = CableFailure,
    };
}

public sealed record ModuleReply(byte Address, SourceResult<Identification> Identification);

/// <summary>
/// Qué se le pregunta a cada generación de coche y cómo se interpretan las respuestas: <see cref="KwpSource"/> para la serie E y
/// <see cref="UdsSource"/> para la F. No decide qué se permite.
/// </summary>
public interface IDiagnosisSource
{
    /// <summary>Identificación a todas las centralitas. Una entrada por cada una que contesta.</summary>
    SourceResult<IReadOnlyList<ModuleReply>> Discover();

    /// <param name="once">Sin repetir la petición si no contesta.</param>
    SourceResult<Identification> Identify(byte address, bool once = false);

    SourceResult<IReadOnlyList<FaultEntry>> ReadFaults(byte address);

    /// <param name="variant">Null para pedirlo sin interpretar (variante desconocida o inmadura).</param>
    /// <returns>Valor null con estado Ok: no se interpreta o la centralita no guarda detalle.</returns>
    SourceResult<FaultDetail?> ReadFaultDetail(byte address, int code, VariantData? variant);

    SourceResult<IReadOnlyList<FaultEntry>> ReadInfoMemory(byte address);

    SourceResult<IReadOnlyList<ServiceInterval>> ReadServiceIntervals(byte address);

    SourceResult<string> ReadVin();

    /// <param name="define">En la serie E, la primera petición define la lista y las siguientes solo la releen.</param>
    /// <param name="once">Sin repetir la petición si no contesta.</param>
    /// <returns>En la serie F pueden faltar valores que esa DDE no tenga; en la E, o vienen todos o ninguno.</returns>
    SourceResult<IReadOnlyList<LiveValue>> ReadEngineValues(
        IReadOnlyList<ParameterDefinition> parameters, bool define, bool once = false);

    SourceResult<bool> ClearFaults(OperationGrant grant);
}
