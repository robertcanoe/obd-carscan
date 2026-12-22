using System.Security.Cryptography;
using System.Text;

namespace ObdCarScan.Service.Security;

/// <summary>Clave que se genera en cada arranque. Sin ella no hay acceso a la API.</summary>
public sealed class SessionKey(string? value = null)
{
    public string Value { get; } = value ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public bool Matches(string? candidate) => candidate is not null && CryptographicOperations.FixedTimeEquals(
        Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(Value));
}

/// <summary>
/// Sección 6.7. Que sea local no lo hace seguro: cualquier página del navegador puede intentar llamar a
/// <c>localhost</c>. Se exige que <c>Host</c> y <c>Origin</c> sean los propios (también frena la
/// reasignación de DNS) y la clave de sesión para la API y el WebSocket.
/// </summary>
public static class LocalSecurity
{
    public const string KeyHeader = "X-Session-Key";

    public const string ClientHeader = "X-Client-Id";

    public const string Protocol = "obdcs.v1";

    public const string KeyProtocolPrefix = "obdcs.key.";

    public static void UseLocalSecurity(this IApplicationBuilder app, SessionKey key, ServiceOptions options) =>
        app.Use(async (context, next) =>
        {
            var port = context.Connection.LocalPort;
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers.ContentSecurityPolicy =
                "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
                $"connect-src 'self' ws://127.0.0.1:{port} ws://localhost:{port}; frame-ancestors 'none'; base-uri 'none'";

            if (!OwnHost(context.Request.Host, port))
            {
                await Reject(context, StatusCodes.Status403Forbidden, "Host no permitido.");
                return;
            }

            var origin = context.Request.Headers.Origin.ToString();
            var webSocket = context.WebSockets.IsWebSocketRequest;
            if ((origin.Length > 0 || webSocket) && !OwnOrigin(origin, port, options.DevOrigin))
            {
                await Reject(context, StatusCodes.Status403Forbidden, "Origen no permitido.");
                return;
            }

            var path = context.Request.Path;
            if (path.StartsWithSegments("/api") || path.StartsWithSegments("/ws"))
            {
                headers.CacheControl = "no-store";
                if (!key.Matches(webSocket ? KeyFromProtocols(context) : context.Request.Headers[KeyHeader].ToString()))
                {
                    await Reject(context, StatusCodes.Status401Unauthorized, "Falta la clave de sesión o no es la de este arranque.");
                    return;
                }
            }

            await next(context);
        });

    private static bool OwnHost(HostString host, int port) =>
        host.Port == port && host.Host is "127.0.0.1" or "localhost";

    private static bool OwnOrigin(string origin, int port, string? devOrigin) =>
        origin == $"http://127.0.0.1:{port}" || origin == $"http://localhost:{port}"
        || (devOrigin is not null && origin == devOrigin);

    private static string? KeyFromProtocols(HttpContext context) => context.WebSockets.WebSocketRequestedProtocols
        .FirstOrDefault(p => p.StartsWith(KeyProtocolPrefix, StringComparison.Ordinal))?[KeyProtocolPrefix.Length..];

    private static Task Reject(HttpContext context, int status, string message)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { error = message });
    }
}
