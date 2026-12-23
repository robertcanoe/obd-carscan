using System.Reflection;
using ObdCarScan.Diagnostics.Policy;

namespace ObdCarScan.Tests.Support;

/// <summary>
/// Un cierre de escritura abierto. En el programa no existe ni se puede crear: aquí se fabrica por reflexión, y solo para seguir
/// probando contra un coche simulado el código de borrado que se conserva para una fase posterior.
/// </summary>
internal static class OpenWrites
{
    public static WriteLock Lock { get; } = (WriteLock)typeof(WriteLock)
        .GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, [typeof(bool)])!.Invoke([true]);
}
