using ObdCarScan.Service.Security;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Launch;

/// <summary>
/// Dónde está la aplicación que ya usa estos datos, para volver a ella en lugar de fallar. Su dirección lleva la clave de la
/// sesión: se guarda en un fichero que solo puede leer el usuario y se borra al cerrar.
/// </summary>
internal static class RunningInstance
{
    /// <summary>
    /// Solo se le pregunta cuando otro programa tiene los datos: está vivo, y con el ordenador ocupado puede tardar en contestar.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public static string PathOf(ServiceOptions options) => options.Database + ".url";

    public static void Announce(ServiceOptions options, string url)
    {
        try
        {
            PrivateFiles.Create(PathOf(options));
            File.WriteAllText(PathOf(options), url);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Sin él todo funciona igual, salvo volver a esta ventana al abrir el programa otra vez.
        }
    }

    public static void Forget(ServiceOptions options)
    {
        try
        {
            File.Delete(PathOf(options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // La clave que contiene ya no vale.
        }
    }

    /// <returns>Su dirección, solo si contesta con esa clave.</returns>
    public static async Task<string?> Find(ServiceOptions options)
    {
        try
        {
            var url = (await File.ReadAllTextAsync(PathOf(options))).Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttp || !address.IsLoopback
                || !address.Fragment.StartsWith("#k=", StringComparison.Ordinal))
            {
                return null;
            }

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false }) { Timeout = Patience };
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(address, "/api/session"));
            request.Headers.Add(LocalSecurity.KeyHeader, address.Fragment["#k=".Length..]);
            using var response = await http.SendAsync(request);
            return response.IsSuccessStatusCode ? url : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException
                                  or FormatException)
        {
            return null;
        }
    }
}
