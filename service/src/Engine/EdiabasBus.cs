using System.Diagnostics;
using System.Text;
using EdiabasLib;
using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Engine;

/// <summary>El puerto no se pudo abrir.</summary>
public sealed class BusOpenException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// <see cref="IEcuBus"/> sobre EdInterfaceObd con el concepto D-CAN (<c>0x0110</c>): telegramas
/// sueltos, sin ficheros de BMW. No decide qué se puede enviar (eso lo hace la política) y no es
/// seguro entre hilos: lo usa un solo trabajador.
/// </summary>
public sealed class EdiabasBus : IEcuBus
{
    private const uint ConceptDCan = 0x0110;
    private const int Nr78TimeoutMs = 5000;
    private const int Nr78Retries = 5;
    private const int MaxFunctionalReplies = 64;

    /// <summary>
    /// EdInterfaceObd guarda el puerto y su hilo en variables estáticas: en un proceso solo puede haber
    /// un cable abierto.
    /// </summary>
    private static int _openInstances;

    private readonly EdiabasNet _ediabas;
    private readonly EdInterfaceObd _interface;
    private int _configuredTimeout = -1;
    private bool _disposed;

    static EdiabasBus() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private EdiabasBus(EdiabasNet ediabas, EdInterfaceObd obd)
    {
        _ediabas = ediabas;
        _interface = obd;
    }

    /// <summary>Abre un puerto serie del sistema (por ejemplo <c>/dev/serial/by-id/…</c> o <c>COM3</c>).</summary>
    public static EdiabasBus OpenSerial(string port) => Open(port, virtualPort: null);

    /// <summary>Usa un puerto virtual en lugar del sistema.</summary>
    public static EdiabasBus OpenVirtual(IVirtualSerialPort port) => Open("VIRTUAL", port);

    public bool IsOpen => !_disposed;

    private static EdiabasBus Open(string port, IVirtualSerialPort? virtualPort)
    {
        if (Interlocked.CompareExchange(ref _openInstances, 1, 0) != 0)
        {
            throw new BusOpenException("Ya hay un cable abierto en este proceso.");
        }

        var ediabas = new EdiabasNet();
        var obd = new EdInterfaceObd();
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

            return new EdiabasBus(ediabas, obd);
        }
        catch (Exception e)
        {
            ediabas.Dispose();
            Interlocked.Exchange(ref _openInstances, 0);
            throw e as BusOpenException ?? new BusOpenException($"No se pudo abrir {port}: {Describe(e)}", e);
        }
    }

    private static void Attach(EdInterfaceObd obd, IVirtualSerialPort port)
    {
        obd.InterfaceConnectFunc = (_, _) => port.Open();
        obd.InterfaceDisconnectFunc = () =>
        {
            port.Close();
            return true;
        };
        obd.InterfaceSetConfigFunc = (_, _, _, _, _) => EdInterfaceObd.InterfaceErrorResult.NoError;
        obd.InterfaceSetDtrFunc = _ => true;
        obd.InterfaceSetRtsFunc = _ => true;
        obd.InterfaceGetDsrFunc = (out bool dsr) =>
        {
            dsr = true;
            return true;
        };
        obd.InterfaceSetBreakFunc = _ => true;
        obd.InterfacePurgeInBufferFunc = () =>
        {
            port.DiscardInput();
            return true;
        };
        obd.InterfaceSendDataFunc = (data, length, _, _) => port.Write(data.AsSpan(0, length));
        obd.InterfaceReceiveDataFunc = (buffer, offset, length, timeout, interByte, _) =>
            port.Read(buffer.AsSpan(offset, length), timeout, interByte);
    }

    public Exchange Send(byte address, ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        var requestCopy = request.ToArray();
        var telegram = BmwFastFrame.Physical(address, request);
        var attempts = options.Retry ? 2 : 1;
        try
        {
            Configure(options);
            _interface.ResponseCount = 0;
            if (!_interface.TransmitData(telegram, out var response))
            {
                return Failed(address, requestCopy, started, watch, ExchangeStatus.CommError, "Sin datos del motor");
            }

            return Interpret(address, requestCopy, response, started, watch);
        }
        catch (EdiabasNet.EdiabasNetException e)
        {
            return Failed(address, requestCopy, started, watch, Classify(e, attempts), e.ErrorCode.ToString());
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            return Failed(address, requestCopy, started, watch, ExchangeStatus.CableError, e.Message);
        }
    }

    public IReadOnlyList<Exchange> SendFunctional(ReadOnlySpan<byte> request, ExchangeOptions options)
    {
        var started = DateTimeOffset.Now;
        var watch = Stopwatch.StartNew();
        var requestCopy = request.ToArray();
        var telegram = BmwFastFrame.Functional(request);
        var attempts = options.Retry ? 2 : 1;
        var replies = new List<Exchange>();
        try
        {
            Configure(options);
            _interface.ResponseCount = 0;
            byte[] send = telegram;
            while (replies.Count < MaxFunctionalReplies)
            {
                if (!_interface.TransmitData(send, out var response))
                {
                    break;
                }

                replies.Add(InterpretFunctional(requestCopy, response, started, watch));
                send = [];
                _interface.ResponseCount = 0;
            }
        }
        catch (EdiabasNet.EdiabasNetException e)
        {
            var status = Classify(e, replies.Count == 0 ? attempts : 0);
            // Tras la primera respuesta, IFH_0009 sin ningún byte es simplemente el final.
            if (replies.Count == 0 || status != ExchangeStatus.NoResponse)
            {
                replies.Add(Failed(0xEF, requestCopy, started, watch, status, e.ErrorCode.ToString()));
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            replies.Add(Failed(0xEF, requestCopy, started, watch, ExchangeStatus.CableError, e.Message));
        }

        return replies;
    }

    /// <summary>
    /// <c>IFH_0009</c> vale para «no contesta nadie» y para «llegó basura»: la diferencia es si se
    /// recibió algo más que el eco de cada intento.
    /// </summary>
    private ExchangeStatus Classify(EdiabasNet.EdiabasNetException e, int echoes) => e.ErrorCode switch
    {
        EdiabasNet.ErrorCodes.EDIABAS_IFH_0009 =>
            _interface.ResponseCount > echoes ? ExchangeStatus.CommError : ExchangeStatus.NoResponse,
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
            _interface.CommParameter = parameters;
            _configuredTimeout = options.TimeoutMs;
        }

        // Las lecturas se repiten una vez si no hay respuesta, como hacen los SGBD; las escrituras, nunca.
        _interface.CommRepeats = options.Retry ? 1u : 0u;
        _ediabas.SetConfigProperty("RetryComm", options.Retry ? "1" : "0");
    }

    private static Exchange Interpret(
        byte address, byte[] request, byte[] frame, DateTimeOffset started, Stopwatch watch)
    {
        if (!BmwFastFrame.TryParse(frame, out var target, out var source, out var data)
            || target != BmwFastFrame.TesterAddress || source != address)
        {
            return Failed(address, request, started, watch, ExchangeStatus.CommError, "Telegrama no válido");
        }

        return Answer(address, request, data, started, watch);
    }

    private static Exchange InterpretFunctional(byte[] request, byte[] frame, DateTimeOffset started, Stopwatch watch)
    {
        if (!BmwFastFrame.TryParse(frame, out var target, out var source, out var data)
            || target != BmwFastFrame.TesterAddress)
        {
            return Failed(0xEF, request, started, watch, ExchangeStatus.CommError, "Telegrama no válido");
        }

        return Answer(source, request, data, started, watch);
    }

    private static Exchange Answer(byte address, byte[] request, byte[] data, DateTimeOffset started, Stopwatch watch)
    {
        var status = ExchangeStatus.Ok;
        byte? negative = null;
        if (data.Length >= 3 && data[0] == 0x7F && data[1] == request[0])
        {
            status = ExchangeStatus.Rejected;
            negative = data[2];
        }
        else if (data[0] != (byte)(request[0] + 0x40))
        {
            // Una respuesta de otro servicio (por ejemplo, rezagada) no se da por buena.
            status = ExchangeStatus.CommError;
        }

        return new Exchange
        {
            Address = address,
            Request = request,
            Response = data,
            Status = status,
            NegativeResponseCode = negative,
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
