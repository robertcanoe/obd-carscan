namespace ObdCarScan.Engine;

/// <summary>
/// Junta las tramas de una respuesta (ISO 15765-2). De una larga, cada trama dice su turno: si falta, sobra o se repite alguna, no vale
/// nada de ella.
/// </summary>
internal sealed class IsoTpReader
{
    private const int FrameData = 7;

    private byte[]? _message;
    private int _received;
    private int _turn;

    /// <summary>Se está a mitad de una respuesta larga.</summary>
    public bool Incomplete => _message is not null;

    /// <param name="frame">Los bytes de una trama. Detrás de los que dice llevar puede venir relleno.</param>
    /// <returns>La respuesta entera, o null si todavía faltan tramas.</returns>
    /// <exception cref="InvalidDataException">No es la trama que toca.</exception>
    public byte[]? Add(ReadOnlySpan<byte> frame)
    {
        if (frame.IsEmpty)
        {
            throw new InvalidDataException("Trama vacía.");
        }

        var low = frame[0] & 0x0F;
        switch (frame[0] >> 4)
        {
            case 0 when _message is null && low is > 0 and <= FrameData && frame.Length > low:
                return frame.Slice(1, low).ToArray();
            case 1 when _message is null && frame.Length == 8 && ((low << 8) | frame[1]) is > FrameData and var length:
                _message = new byte[length];
                frame[2..].CopyTo(_message);
                _received = frame.Length - 2;
                _turn = 1;
                return null;
            case 2 when _message is not null:
                var wanted = Math.Min(FrameData, _message.Length - _received);
                if (low != _turn || frame.Length <= wanted)
                {
                    _message = null;
                    throw new InvalidDataException("Falta una parte de la respuesta.");
                }

                frame.Slice(1, wanted).CopyTo(_message.AsSpan(_received));
                _received += wanted;
                _turn = (_turn + 1) & 0x0F;
                if (_received < _message.Length)
                {
                    return null;
                }

                var message = _message;
                _message = null;
                return message;
            default:
                _message = null;
                throw new InvalidDataException("Trama fuera de sitio.");
        }
    }
}
