using System.Diagnostics;
using System.Text;
using EdiabasLib;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Engine;

/// <summary>El puerto no se pudo abrir.</summary>
public sealed class BusOpenException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// <see cref="IEcuBus"/> sobre EdInterfaceObd con el concepto D-CAN (<c>0x0110</c>): telegramas
/// sueltos, sin ficheros de BMW. Qué conviene preguntar lo decide la política, pero aquí está el último punto antes del
/// cable, y por él solo pasan lecturas (<see cref="WriteLock"/>). No es seguro entre hilos: lo usa un solo trabajador.
/// </summary>
public sealed class EdiabasBus : IEcuBus
{
    private const uint ConceptDCan = 0x0110;

    /// <summary>Lo que KWP2000 da a una centralita que ha pedido tiempo para volver a decir algo (P2*).</summary>
    private const int Nr78TimeoutMs = 5000;

    /// <summary>
    /// El motor devuelve el control al segundo «ocupada» y es esta clase la que sigue escuchando: así la espera la
    /// limita el tiempo y no el número de avisos, y agotarla no se confunde con un rechazo.
    /// </summary>
    private const int Nr78Retries = 0;
    private const int MaxFunctionalReplies = 64;

    /// <summary>Cuántas tramas que no contestan a la petición se dejan pasar antes de darla por perdida.</summary>
    private const int MaxForeignFrames = 8;

    /// <summary>
    /// EdInterfaceObd guarda el puerto y su hilo en variables estáticas: en un proceso solo puede haber
    /// un cable abierto.
    /// </summary>
    private static int _openInstances;

    private readonly EdiabasNet _ediabas;
    private readonly EdInterfaceObd _interface;
    private readonly WriteLock _writes;
    private int _configuredTimeout = -1;
    private bool _disposed;

    static EdiabasBus() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private EdiabasBus(EdiabasNet ediabas, EdInterfaceObd obd, WriteLock writes)
    {
        _ediabas = ediabas;
        _interface = obd;
        _writes = writes;
    }

    /// <summary>
    /// Abre un puerto serie del sistema (por ejemplo <c>/dev/serial/by-id/…</c> o <c>COM3</c>). Siempre en solo lectura: no hay
    /// forma de pedir otra cosa.
    /// </summary>
    public static EdiabasBus OpenSerial(string port) => Open(port, virtualPort: null, WriteLock.Closed);

    /// <summary>Usa un puerto virtual en lugar del sistema.</summary>
    /// <param name="writes">Por defecto, cerrado. Solo las pruebas del código de borrado tienen uno abierto.</param>
    public static EdiabasBus OpenVirtual(IVirtualSerialPort port, WriteLock? writes = null) =>
        Open("VIRTUAL", port, writes ?? WriteLock.Closed);

    public bool IsOpen => !_disposed;

    private static EdiabasBus Open(string port, IVirtualSerialPort? virtualPort, WriteLock writes)
    {
        if (Interlocked.CompareExchange(ref _openInstances, 1, 0) != 0)
        {
            throw new BusOpenException("Ya hay un cable abierto en este proceso.");
        }

        var ediabas = new EdiabasNet();
        var obd = virtualPort is null ? new SystemPortInterface() : new EdInterfaceObd();
        try
        {
            ediabas.EdInterfaceClass = obd;
            if (virtualPort is not null)
            {
                Attach(obd, virtualPort);
            }

            // ComPort se asigna después de EdInterfaceClass (si no, EDIABAS_IFH_0018).
            obd.ComPort = port;
            if (!obd.InterfaceConnect())
            {
                throw new BusOpenException($"No se pudo abrir {port}.");
            }

            return new EdiabasBus(ediabas, obd, writes);
        }
        catch (Exception e)
        {
            ediabas.Dispose();
            Interlocked.Exchange(ref _openInstances, 0);
            throw e as BusOpenException ?? new BusOpenException($"No se pudo abrir {port}: {Describe(e)}", e);
        }
    }

    /// <remarks>
    /// El motor llama a casi todo esto desde un hilo suyo: una excepción ahí cerraría el programa. Con el puerto del sistema la
    /// convierte él en un fallo, y aquí se hace lo mismo.
    /// </remarks>
    private static void Attach(EdInterfaceObd obd, IVirtualSerialPort port)
    {
        obd.InterfaceConnectFunc = (_, _) => Works(port.Open);
        obd.InterfaceDisconnectFunc = () => Works(() =>
        {
            port.Close();
            return true;
        });
        obd.InterfaceSetConfigFunc = (_, _, _, _, _) => Works(port.Configure)
            ? EdInterfaceObd.InterfaceErrorResult.NoError
            : EdInterfaceObd.InterfaceErrorResult.ConfigError;
        obd.InterfaceSetDtrFunc = _ => Works(port.Configure);
        obd.InterfaceSetRtsFunc = _ => Works(port.Configure);
        obd.InterfaceGetDsrFunc = (out bool dsr) =>
        {
            dsr = true;
            return true;
        };
        obd.InterfaceSetBreakFunc = _ => true;
        obd.InterfacePurgeInBufferFunc = () => Works(() =>
        {
            port.DiscardInput();
            return true;
        });
        obd.InterfaceSendDataFunc = (data, length, _, _) => Works(() => port.Write(data.AsSpan(0, length)));
        obd.InterfaceReceiveDataFunc = (buffer, offset, length, timeout, interByte, _) =>
            Works(() => port.Read(buffer.AsSpan(offset, length), timeout, interByte));
    }

    private static bool Works(Func<bool> step)
    {
        try
        {
            return step();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException or TimeoutException)
        {
            return false;
        }
    }

    /// <exception cref="WriteBlockedException">No es una lectura permitida: no se envía.</exception>
    public Exchange Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        _writes.Check(request, functional: false);
        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        var requestCopy = request.ToArray();
        var telegram = BmwFastFrame.Physical(address, request);
        // Sin nada que enviar, el motor solo sigue escuchando: la petición no se repite.
        byte[] listen = [];
        var send = telegram;
        // Por lo que es, y no por cómo se ha pedido: una escritura no se repite nunca, porque no se sabe si llegó.
        var repeatable = HardLimits.Shape(request) == OperationClass.Read;
        var resent = false;
        var foreign = 0;
        long? busyAt = null;
        Exchange Fail(ExchangeStatus status, string error) =>
            Failed(address, requestCopy, started, watch, status, error) with { Resent = resent };

        try
        {
            Configure(options);
            while (true)
            {
                byte[] response;
                try
                {
                    _interface.ResponseCount = 0;
                    if (!_interface.TransmitData(send, out response))
                    {
                        return Fail(ExchangeStatus.CommError, "Sin datos del motor");
                    }
                }
                catch (EdiabasNet.EdiabasNetException e)
                {
                    var status = Classify(e, send.Length == 0 ? 0 : options.Retry ? 2 : 1);
                    if (e.ErrorCode == EdiabasNet.ErrorCodes.EDIABAS_IFH_0003 && repeatable && !resent)
                    {
                        // No volvió el eco, o llegó mezclado con una respuesta rezagada. Uno suelto no quiere decir que el cable
                        // no funcione; dos seguidos, sí.
                        resent = true;
                        send = telegram;
                        continue;
                    }

                    if (status == ExchangeStatus.NoResponse && busyAt is { } at
                        && watch.ElapsedMilliseconds - at < Nr78TimeoutMs && watch.ElapsedMilliseconds < options.PatienceMs)
                    {
                        send = listen;
                        continue;
                    }

                    // Tras pedir tiempo, un silencio y una respuesta dañada son lo mismo: no hubo respuesta definitiva.
                    return Fail(
                        status == ExchangeStatus.CableError ? status
                        : busyAt is not null ? ExchangeStatus.StillBusy
                        : foreign > 0 ? ExchangeStatus.CommError
                        : status,
                        e.ErrorCode.ToString());
                }

                send = listen;
                switch (Recognize(address, requestCopy, response, out var data))
                {
                    case Reply.Final:
                        return Answer(address, requestCopy, data, started, watch) with { Resent = resent };
                    case Reply.Busy:
                        busyAt = watch.ElapsedMilliseconds;
                        break;
                    // Una respuesta rezagada o de otra centralita: la buena puede venir detrás.
                    default:
                        foreign++;
                        break;
                }

                if (foreign > MaxForeignFrames)
                {
                    return Fail(ExchangeStatus.CommError, "Contestan a otra cosa");
                }

                if (watch.ElapsedMilliseconds > options.PatienceMs)
                {
                    return Fail(busyAt is null ? ExchangeStatus.CommError : ExchangeStatus.StillBusy, "Se agotó la espera");
                }
            }
        }
        catch (EdiabasNet.EdiabasNetException e)
        {
            // Al preparar el puerto, antes de enviar nada: el cable ya no estaba.
            return Fail(ExchangeStatus.CableError, e.ErrorCode.ToString());
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return Fail(ExchangeStatus.CableError, e.Message);
        }
    }

    /// <exception cref="WriteBlockedException">Solo se puede preguntar a todas quiénes son.</exception>
    public IReadOnlyList<Exchange> SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        _writes.Check(request, functional: true);
        var requestCopy = request.ToArray();
        var replies = Broadcast(requestCopy, options);
        // Si no volvió ni el eco, no la ha oído nadie: repetirla no hace que contesten dos veces.
        return replies is [{ Status: ExchangeStatus.CableError }]
            ? [.. Broadcast(requestCopy, options).Select(r => r with { Resent = true })]
            : replies;
    }

    private List<Exchange> Broadcast(byte[] requestCopy, ExchangeOptions options)
    {
        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        var telegram = BmwFastFrame.Functional(requestCopy);
        var attempts = options.Retry ? 2 : 1;
        var answered = false;
        var replies = new List<Exchange>();
        try
        {
            Configure(options);
            _interface.ResponseCount = 0;
            byte[] send = telegram;
            for (var frames = 0; frames < MaxFunctionalReplies && watch.ElapsedMilliseconds < options.PatienceMs; frames++)
            {
                if (!_interface.TransmitData(send, out var response))
                {
                    break;
                }

                send = [];
                answered = true;
                _interface.ResponseCount = 0;
                switch (Recognize(null, requestCopy, response, out var data))
                {
                    case Reply.Final:
                        replies.Add(Answer(response[2], requestCopy, data, started, watch));
                        break;
                    case Reply.Garbled:
                        replies.Add(Failed(BmwFastFrame.FunctionalFor(requestCopy), requestCopy, started, watch, ExchangeStatus.CommError, "Telegrama no válido"));
                        break;
                }
            }
        }
        catch (EdiabasNet.EdiabasNetException e)
        {
            var status = Classify(e, answered ? 0 : attempts);
            // Tras la primera respuesta, IFH_0009 sin ningún byte es simplemente el final.
            if (replies.Count == 0 || status != ExchangeStatus.NoResponse)
            {
                replies.Add(Failed(BmwFastFrame.FunctionalFor(requestCopy), requestCopy, started, watch, status, e.ErrorCode.ToString()));
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            replies.Add(Failed(BmwFastFrame.FunctionalFor(requestCopy), requestCopy, started, watch, ExchangeStatus.CableError, e.Message));
        }

        return replies;
    }

    /// <summary>
    /// <c>IFH_0009</c> vale para «no contesta nadie» y para «llegó basura»: la diferencia es si se
    /// recibió algo más que el eco de cada intento. <c>IFH_0003</c> es que no volvió el eco: sin nada en su lugar, el
    /// cable no funciona; con algo, se cruzó una respuesta rezagada.
    /// </summary>
    private ExchangeStatus Classify(EdiabasNet.EdiabasNetException e, int echoes) => e.ErrorCode switch
    {
        EdiabasNet.ErrorCodes.EDIABAS_IFH_0009 =>
            _interface.ResponseCount > echoes ? ExchangeStatus.CommError : ExchangeStatus.NoResponse,
        EdiabasNet.ErrorCodes.EDIABAS_IFH_0003 when _interface.ResponseCount > 0 => ExchangeStatus.CommError,
        _ => ExchangeStatus.CableError,
    };

    private void Configure(ExchangeOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_configuredTimeout != options.TimeoutMs)
        {
            var parameters = new uint[30];
            parameters[0] = ConceptDCan;
            parameters[7] = (uint)options.TimeoutMs;
            parameters[9] = Nr78TimeoutMs;
            parameters[10] = Nr78Retries;
            // Si falla a medias, la próxima vez se configura entero otra vez.
            _configuredTimeout = -1;
            _interface.CommParameter = parameters;
            _configuredTimeout = options.TimeoutMs;
        }

        // Las lecturas se repiten una vez si no hay respuesta, como hacen los SGBD; las escrituras, nunca.
        _interface.CommRepeats = options.Retry ? 1u : 0u;
        _ediabas.SetConfigProperty("RetryComm", options.Retry ? "1" : "0");
    }

    private enum Reply
    {
        /// <summary>La respuesta definitiva a esta petición, positiva o negativa.</summary>
        Final,
        /// <summary>«Ocupada»: la respuesta viene después.</summary>
        Busy,
        /// <summary>Válida, pero de otra centralita o de otra petición.</summary>
        Foreign,
        /// <summary>No es un telegrama.</summary>
        Garbled,
    }

    /// <summary>Si un telegrama contesta a la petición: de quién viene, a qué servicio y a qué identificador.</summary>
    /// <param name="address">Null si se preguntó a todas las centralitas.</param>
    private static Reply Recognize(byte? address, byte[] request, byte[] frame, out byte[] data)
    {
        if (!BmwFastFrame.TryParse(frame, out var target, out var source, out data))
        {
            return Reply.Garbled;
        }

        if (target != BmwFastFrame.TesterAddress || (address is { } expected && source != expected))
        {
            return Reply.Foreign;
        }

        if (data is [0x7F, var service, var code, ..])
        {
            return service != request[0] ? Reply.Foreign : code == 0x78 ? Reply.Busy : Reply.Final;
        }

        return Answers.IsAnswerTo(request, data) ? Reply.Final : Reply.Foreign;
    }

    private static Exchange Answer(byte address, byte[] request, byte[] data, DateTimeOffset started, Stopwatch watch)
    {
        var rejected = data[0] == 0x7F;
        return new Exchange
        {
            Address = address,
            Request = request,
            Response = data,
            Status = rejected ? ExchangeStatus.Rejected : ExchangeStatus.Ok,
            NegativeResponseCode = rejected ? data[2] : null,
            StartedAt = started,
            Duration = watch.Elapsed,
        };
    }

    private static Exchange Failed(
        byte address, byte[] request, DateTimeOffset started, Stopwatch watch,
        ExchangeStatus status, string error) => new()
        {
            Address = address,
            Request = request,
            Status = status,
            StartedAt = started,
            Duration = watch.Elapsed,
            Error = error,
        };

    private static string Describe(Exception e) =>
        e is EdiabasNet.EdiabasNetException ediabas ? ediabas.ErrorCode.ToString() : e.Message;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _interface.InterfaceDisconnect();
        }
        catch (Exception)
        {
            // El cable puede haber desaparecido: cerrar no debe fallar por eso.
        }

        _ediabas.Dispose();
        Interlocked.Exchange(ref _openInstances, 0);
    }
}
