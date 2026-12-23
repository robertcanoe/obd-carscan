using System.Text.Json;
using System.Text.Json.Serialization;

namespace ObdCarScan.Service.Api;

/// <summary>El mismo JSON para la API y el WebSocket: camelCase y enumerados en snake_case.</summary>
public static class ApiJson
{
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
        // Los números son números: así los tipos generados del frontend no admiten texto.
        options.NumberHandling = JsonNumberHandling.Strict;
        return options;
    }
}
