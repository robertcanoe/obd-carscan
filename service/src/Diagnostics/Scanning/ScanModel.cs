using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Scanning;

/// <summary>Una avería leída en un escaneo.</summary>
public sealed record ScannedFault(int Code, byte Status)
{
    public ResultStatus DetailStatus { get; init; } = ResultStatus.Ok;

    public string? DetailProblem { get; init; }

    /// <summary>Detalle interpretado; null si no lo hay o la variante no permite interpretarlo.</summary>
    public FaultDetail? Detail { get; init; }

    /// <summary>Respuesta al detalle tal como llegó.</summary>
    public byte[]? RawDetail { get; init; }
}

/// <summary>Lo que se sabe de un módulo tras un escaneo.</summary>
public sealed record ModuleScan(byte Address)
{
    /// <summary>De qué generación es: el mismo byte de estado significa cosas distintas en cada una.</summary>
    public DiagnosticProtocol Protocol { get; init; }

    /// <summary>Si la centralita contestó.</summary>
    public ResultStatus Status { get; init; } = ResultStatus.Ok;

    public string? Problem { get; init; }

    public Identification? Identification { get; init; }

    public byte[]? RawIdentification { get; init; }

    /// <summary>Variante reconocida, o null («no identificado»).</summary>
    public string? Sgbd { get; init; }

    /// <summary>Variante con tablas sin madurar (0.x): sus datos se muestran en bruto.</summary>
    public bool Immature { get; init; }

    public ResultStatus FaultsStatus { get; init; } = ResultStatus.Ok;

    public string? FaultsProblem { get; init; }

    /// <summary>Null si la lista no se pudo leer: nunca una lista vacía en su lugar.</summary>
    public IReadOnlyList<ScannedFault>? Faults { get; init; }

    public ResultStatus InfoStatus { get; init; } = ResultStatus.Ok;

    public IReadOnlyList<FaultEntry>? Info { get; init; }

    /// <summary>Null en los módulos a los que no se les piden intervalos de servicio.</summary>
    public ResultStatus? IntervalsStatus { get; init; }

    public string? IntervalsProblem { get; init; }

    public IReadOnlyList<ServiceInterval>? Intervals { get; init; }
}

public sealed record ScanResult
{
    /// <summary>El coche que se estaba leyendo.</summary>
    public CarModel Model { get; init; } = CarModel.E90;

    public required DateTimeOffset StartedAt { get; init; }

    public DateTimeOffset? FinishedAt { get; init; }

    /// <summary>False si se interrumpió (cable, cancelación).</summary>
    public bool Complete { get; init; }

    public string? Problem { get; init; }

    public required IReadOnlyList<ModuleScan> Modules { get; init; }

    /// <summary>Direcciones de un reintento parcial; null si fue un escaneo completo.</summary>
    public IReadOnlyList<byte>? Scope { get; init; }

    public string? Vin { get; init; }

    /// <summary>La tensión más baja de la batería leída durante el escaneo, en voltios.</summary>
    public double? Voltage { get; init; }

    /// <summary>Kilometraje que dio la DDE en el momento del escaneo.</summary>
    public int? OdometerKm { get; init; }

    /// <summary>Datos del filtro de partículas; null si no se pidieron.</summary>
    public FilterReading? Filter { get; init; }
}

public sealed record ScanProgress(int Module, int Modules, byte? Address, string Step);
