using EdiabasLib;

namespace ObdCarScan.Engine;

/// <summary>
/// EdInterfaceObd con el puerto serie del sistema, corregido en dos cosas que no salen con el simulador:
/// <list type="bullet">
/// <item>
/// <b>Un cable desenchufado lo dejaba esperando para siempre.</b> Cuando el puerto desaparece, el bucle interno de
/// <c>System.IO.Ports.SerialStream</c> termina y no vuelve a arrancar: desde ese momento un envío sin límite de tiempo no acaba
/// nunca, y <c>SerialPort.Close()</c>, que espera a que se vacíe la cola de envíos, tampoco. Con el hilo del motor parado ahí no se
/// podría ni cerrar el programa.
/// </item>
/// <item>
/// <b>Con el ordenador ocupado daba por perdidas respuestas que habían llegado bien.</b> EdiabasLib lee con un límite de 1 ms, y en
/// Linux quien lee es otro hilo, que puede tardar más en despertarse. Medido con una línea perfecta: 14 respuestas cortadas de 6000
/// con ese límite, y ninguna de 6000 con este. La comprobación del cable se las habría achacado al cable.
/// </item>
/// </list>
/// </summary>
internal sealed class SystemPortInterface : EdInterfaceObd
{
    /// <summary>
    /// El telegrama más largo tarda 23 ms en salir, y solo se lee cuando ya ha llegado lo que se va a leer: con un cable enchufado
    /// nunca se llega a esperar esto.
    /// </summary>
    internal const int PatienceMs = 1000;

    public override bool InterfaceConnect()
    {
        SerialPort.WriteTimeout = PatienceMs;
        if (!base.InterfaceConnect())
        {
            return false;
        }

        // Después de abrir: EdiabasLib pone su límite justo antes.
        SerialPort.ReadTimeout = PatienceMs;
        return true;
    }

    public override bool InterfaceDisconnect()
    {
        Release();
        return base.InterfaceDisconnect();
    }

    /// <summary>
    /// Suelta el puerto por debajo de SerialPort, que así ya lo encuentra cerrado: esto sí da por fallidos los envíos pendientes en
    /// vez de esperarlos.
    /// </summary>
    private static void Release()
    {
        try
        {
            if (SerialPort.IsOpen)
            {
                SerialPort.BaseStream.Dispose();
            }
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            // Ya no está: era lo que se quería.
        }
    }
}
