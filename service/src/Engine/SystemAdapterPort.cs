using System.IO.Ports;

namespace ObdCarScan.Engine;

/// <summary>Un adaptador OBD en un puerto serie del sistema.</summary>
internal sealed class SystemAdapterPort : IAdapterPort
{
    /// <summary>La línea más larga tarda un par de milisegundos en salir: solo se llega a esto si el adaptador ya no está.</summary>
    private const int WriteTimeoutMs = 1000;

    private readonly SerialPort _serial;
    private readonly Stream _stream;
    private byte[] _buffer = new byte[256];

    public SystemAdapterPort(string name, int speed)
    {
        _serial = Open(name, speed);
        _stream = _serial.BaseStream;
    }

    /// <summary>
    /// Con las líneas DTR y RTS puestas, como hace cualquier programa. Hay puertos que no las tienen, y a un adaptador no le hacen falta:
    /// entonces, sin ellas.
    /// </summary>
    private static SerialPort Open(string name, int speed)
    {
        try
        {
            return Open(name, speed, lines: true);
        }
        catch (IOException)
        {
            // Si el motivo era otro, vuelve a fallar igual.
            return Open(name, speed, lines: false);
        }
    }

    private static SerialPort Open(string name, int speed, bool lines)
    {
        var serial = new SerialPort(name, speed, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            WriteTimeout = WriteTimeoutMs,
            ReadTimeout = WriteTimeoutMs,
            DtrEnable = lines,
            RtsEnable = lines,
        };
        try
        {
            serial.Open();
            return serial;
        }
        catch
        {
            serial.Dispose();
            throw;
        }
    }

    public void Write(ReadOnlySpan<byte> data)
    {
        try
        {
            _stream.Write(data);
        }
        catch (TimeoutException e)
        {
            throw new IOException("El adaptador no recoge lo que se le envía.", e);
        }
    }

    public int Read(Span<byte> buffer, int timeoutMs)
    {
        // Con un límite de cero, el puerto del sistema da por vencida la espera sin mirar si había algo.
        if (timeoutMs <= 0 && _serial.BytesToRead == 0)
        {
            return 0;
        }

        if (_buffer.Length < buffer.Length)
        {
            _buffer = new byte[buffer.Length];
        }

        try
        {
            _stream.ReadTimeout = Math.Max(timeoutMs, 1);
            var count = _stream.Read(_buffer, 0, buffer.Length);
            if (count == 0)
            {
                throw new IOException("El adaptador ya no está en el USB.");
            }

            _buffer.AsSpan(0, count).CopyTo(buffer);
            return count;
        }
        catch (TimeoutException)
        {
            return 0;
        }
    }

    /// <remarks>
    /// Por debajo de SerialPort: cerrarlo él espera a que se vacíe la cola de envíos, y con el adaptador desenchufado no se vacía nunca.
    /// </remarks>
    public void Dispose()
    {
        try
        {
            _stream.Dispose();
            _serial.Dispose();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // Ya no está: era lo que se quería.
        }
    }
}
