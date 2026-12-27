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
    /// <summary>
    /// La centralita pidió tiempo (<c>7F xx 78</c>) y no llegó a dar la respuesta definitiva. No es un rechazo: puede
    /// haber hecho lo que se le pidió.
    /// </summary>
    StillBusy,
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

    /// <summary>Se perdió su eco y hubo que enviarla otra vez: el resultado es el de la segunda.</summary>
    public bool Resent { get; init; }

    public bool IsOk => Status == ExchangeStatus.Ok;
}

/// <summary>Cómo enviar una petición.</summary>
/// <param name="Retry">
/// Permitir que el motor repita si no hay respuesta. Nunca en escrituras. Una lectura cuyo eco se pierde se repite siempre una vez:
/// el eco lo devuelve el propio cable, así que eso no insiste a un coche que calla.
/// </param>
/// <param name="TimeoutMs">Espera máxima del primer byte de la respuesta.</param>
/// <param name="PatienceMs">Cuánto se sigue escuchando, sin repetir la petición, a una centralita que pide tiempo.</param>
public sealed record ExchangeOptions(bool Retry, int TimeoutMs, int PatienceMs)
{
    public static ExchangeOptions Read { get; } = new(Retry: true, TimeoutMs: 1200, PatienceMs: 10_000);

    /// <summary>Lo que la aplicación pregunta por su cuenta: una sola vez, sin insistir.</summary>
    public static ExchangeOptions Unattended { get; } = new(Retry: false, TimeoutMs: 1200, PatienceMs: 5_000);

    /// <summary>Nunca se repite; a cambio, se espera más: borrar puede tardar varios segundos.</summary>
    public static ExchangeOptions Write { get; } = new(Retry: false, TimeoutMs: 5_000, PatienceMs: 30_000);

    /// <summary>
    /// Una sola pregunta a todas, y se escucha hasta que pasa un segundo sin que conteste ninguna. Repetirla haría
    /// que contestaran dos veces.
    /// </summary>
    public static ExchangeOptions Functional { get; } = new(Retry: false, TimeoutMs: 1000, PatienceMs: 15_000);
}

/// <summary>Acceso a las centralitas. Lo implementa el motor; no decide si algo está permitido.</summary>
public interface IEcuBus : IDisposable
{
    bool IsOpen { get; }

    Exchange Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options);

    /// <summary>Petición a todas las centralitas a la vez (dirección funcional <c>EF</c> o, en la serie F, <c>DF</c>).</summary>
    /// <returns>
    /// Una entrada por centralita que contesta. Si el cable falla o nadie contesta, una sola
    /// entrada con <see cref="ExchangeStatus.CableError"/> o <see cref="ExchangeStatus.NoResponse"/>.
    /// </returns>
    IReadOnlyList<Exchange> SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options);
}
