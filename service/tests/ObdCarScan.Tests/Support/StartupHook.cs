/// <summary>
/// .NET lo ejecuta antes que el programa si se le pide con <c>DOTNET_STARTUP_HOOKS</c>. Deja en su proceso un hilo atascado que no
/// es de fondo, como el del motor cuando espera a algo que no llega.
/// </summary>
#pragma warning disable CA1050 // .NET lo busca con este nombre y sin espacio de nombres.
internal static class StartupHook
#pragma warning restore CA1050
{
    public static void Initialize() => new Thread(() => Thread.Sleep(Timeout.Infinite)) { Name = "atascado" }.Start();
}
