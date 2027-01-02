using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Policy;

/// <summary>Se ha intentado enviar algo que no es una lectura. No llega nada al cable.</summary>
public sealed class WriteBlockedException(string message) : PolicyViolationException(message);

/// <summary>
/// El cierre de las escrituras. La aplicación es de solo lectura hasta que termine la validación física con el coche, y en el
/// programa solo existe un ejemplar, <see cref="Closed"/>, cerrado.
/// </summary>
/// <remarks>
/// El constructor es privado y no lo llama nadie más: no hay opción, fichero, variable de entorno, dato guardado ni petición que
/// abra el cierre, y abrirlo exige cambiar el código y volver a compilar. Las pruebas del código de borrado, que se conserva
/// para una fase posterior, fabrican uno abierto por reflexión y solo contra un coche simulado: el puerto serie de verdad ni
/// siquiera lo admite (<c>EdiabasBus.OpenSerial</c>).
/// </remarks>
public sealed class WriteLock
{
    /// <summary>Lo que se contesta a quien intenta escribir, venga de donde venga.</summary>
    public const string Reason =
        "La aplicación es de solo lectura: esta versión no puede borrar averías ni escribir nada en el coche.";

    private WriteLock(bool open) => IsOpen = open;

    public static WriteLock Closed { get; } = new(open: false);

    public bool IsOpen { get; }

    /// <summary>
    /// La última comprobación antes del cable: no se fía de nadie. Solo pasan las lecturas conocidas, con su forma exacta. Lo
    /// desconocido no pasa nunca, tampoco con el cierre abierto.
    /// </summary>
    /// <param name="functional">Dirigida a todas las centralitas a la vez: solo se puede preguntar quién es cada una.</param>
    /// <exception cref="WriteBlockedException">No es una de las lecturas permitidas.</exception>
    public void Check(ReadOnlySpan<byte> request, bool functional)
    {
        var shape = HardLimits.Shape(request);
        if (functional ? Answers.IsIdentification(request)
            : shape == OperationClass.Read || (IsOpen && shape == OperationClass.ServiceWrite))
        {
            return;
        }

        throw new WriteBlockedException(shape == OperationClass.ServiceWrite ? Reason : Unknown);
    }

    /// <summary>
    /// Lo mismo para un adaptador OBD. Ahí no hay cierre que abrir: la aplicación no conoce ninguna petición que escriba, y lo que no
    /// es una de sus lecturas no pasa.
    /// </summary>
    /// <exception cref="WriteBlockedException">No es una de las lecturas permitidas.</exception>
    public static void CheckObd(ReadOnlySpan<byte> request)
    {
        if (!ObdRequests.IsRead(request))
        {
            throw new WriteBlockedException(Unknown);
        }
    }

    private const string Unknown = "Petición desconocida: solo se envían las lecturas permitidas.";
}
