namespace ObdCarScan.Diagnostics.Bus;

/// <summary>Resultado de una petición a una centralita. Nunca se confunde un error con una lista vacía.</summary>
public enum ExchangeStatus
{
    /// <summary>Respuesta positiva.</summary>
    Ok,
    /// <summary>La centralita contestó que no (<c>7F</c>).</summary>
    Rejected,
    /// <summary>Nadie contestó.</summary>
    NoResponse,
    /// <summary>Llegó algo que no se puede dar por bueno: suma errónea o respuesta cortada.</summary>
    CommError,
    /// <summary>El cable o el puerto han fallado.</summary>
    CableError,
}

/// <summary>Una petición y lo que volvió, tal como se registra.</summary>
public sealed record Exchange
{
    public required byte Address { get; init; }

    /// <summary>Datos de la petición, sin cabecera ni suma.</summary>
    public required byte[] Request { get; init; }

    public required ExchangeStatus Status { get; init; }

    /// <summary>Datos de la respuesta, sin cabecera ni suma.</summary>
    public byte[]? Response { get; init; }

    /// <summary>Código de rechazo cuando <see cref="Status"/> es <see cref="ExchangeStatus.Rejected"/>.</summary>
    public byte? NegativeResponseCode { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    public required TimeSpan Duration { get; init; }

    /// <summary>Error del motor de diagnosis, para el registro.</summary>
    public string? Error { get; init; }

    public bool IsOk => Status == ExchangeStatus.Ok;
}

/// <summary>Cómo enviar una petición.</summary>
/// <param name="Retry">Permitir que el motor repita si no hay respuesta. Nunca en escrituras.</param>
/// <param name="TimeoutMs">Espera máxima del primer byte de la respuesta.</param>
public sealed record ExchangeOptions(bool Retry, int TimeoutMs)
{
    public static ExchangeOptions Read { get; } = new(Retry: true, TimeoutMs: 1200);

    public static ExchangeOptions Write { get; } = new(Retry: false, TimeoutMs: 1200);

    public static ExchangeOptions Functional { get; } = new(Retry: true, TimeoutMs: 400);
}

/// <summary>Acceso a las centralitas. Lo implementa el motor; no decide si algo está permitido.</summary>
public interface IEcuBus : IDisposable
{
    bool IsOpen { get; }

    Exchange Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options);

    /// <summary>Petición a todas las centralitas a la vez (dirección funcional <c>EF</c>).</summary>
    /// <returns>
    /// Una entrada por centralita que contesta. Si el cable falla o nadie contesta, una sola
    /// entrada con <see cref="ExchangeStatus.CableError"/> o <see cref="ExchangeStatus.NoResponse"/>.
    /// </returns>
    IReadOnlyList<Exchange> SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options);
}
