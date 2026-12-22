using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Security;

namespace ObdCarScan.Service.Api;

/// <summary>Solo la ventana con el control puede cambiar algo; las demás miran.</summary>
public sealed class ControllerOnly(ClientHub hub) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var clientId = context.HttpContext.Request.Headers[LocalSecurity.ClientHeader].ToString();
        return hub.IsController(clientId)
            ? await next(context)
            : TypedResults.Conflict(new ErrorResponse("Esta ventana no tiene el control. Tómalo para hacer cambios."));
    }
}
