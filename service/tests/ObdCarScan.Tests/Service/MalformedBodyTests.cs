using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Service;

/// <summary>
/// Cuerpos estropeados a todas las rutas que reciben uno, sacados del propio documento de la API: cada campo ausente, nulo, vacío,
/// de otro tipo o enorme, también dentro de las listas. La respuesta puede ser que no; nunca un fallo interno.
/// </summary>
public sealed class MalformedBodyTests
{
    private static readonly Func<JsonNode?>[] Oddities =
    [
        () => null, () => "", () => new string('x', 20_000), () => -1, () => 1e308, () => 2147483648L, () => "0001-01-01", () => true,
        () => new JsonArray(), () => new JsonObject(), () => new JsonArray((JsonNode?)null), () => new JsonArray(new JsonObject()),
        () => "\0", () => "' OR 1=1 --",
    ];

    [Fact]
    public async Task Ninguno_acaba_en_un_fallo_interno()
    {
        await using var service = await RunningService.Start(configure: o => o with { Simulate = true });
        await using var window = await service.OpenWindow();
        await service.Connect(window);
        var schemas = Document["components"]!["schemas"]!;
        var sent = 0;
        var failures = new List<string>();
        foreach (var (path, methods) in Document["paths"]!.AsObject())
        {
            foreach (var (method, operation) in methods!.AsObject())
            {
                if (operation!["requestBody"]?["content"]?["application/json"]?["schema"] is not { } schema)
                {
                    continue;
                }

                var target = path.Replace("{id}", "1", StringComparison.Ordinal).Replace("{name}", "INMOT", StringComparison.Ordinal);
                foreach (var body in Spoiled(Sample(schema, schemas)).Prepend(null))
                {
                    var text = body?.ToJsonString() ?? "null";
                    using var request = new HttpRequestMessage(new HttpMethod(method.ToUpperInvariant()), target)
                    {
                        Content = new StringContent(text, new MediaTypeHeaderValue("application/json")),
                    };
                    request.Headers.Add("X-Client-Id", window.ClientId);
                    using var response = await service.Http.SendAsync(request);
                    sent++;
                    if ((int)response.StatusCode >= 500)
                    {
                        failures.Add($"{method} {path} {text[..Math.Min(80, text.Length)]}");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join('\n', failures));
        Assert.True(sent > 500, $"Solo se han enviado {sent}: el documento no se ha leído bien.");
        // Y lo que haya quedado guardado se puede leer.
        foreach (var page in (string[])["/api/session", "/api/panels", "/api/thresholds", "/api/maintenance", "/api/settings"])
        {
            (await service.Http.GetAsync(page)).EnsureSuccessStatusCode();
        }

        (await service.Http.GetAsync("/api/maintenance/report")).EnsureSuccessStatusCode();
    }

    /// <summary>El mismo documento del que salen los tipos de la interfaz.</summary>
    private static readonly JsonObject Document = JsonNode.Parse(File.ReadAllText(Find("frontend/src/api/openapi.json")))!.AsObject();

    private static string Find(string relative)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, relative);
            if (File.Exists(file))
            {
                return file;
            }
        }

        throw new FileNotFoundException(relative);
    }

    private static JsonNode Resolve(JsonNode schema, JsonNode schemas)
    {
        while (true)
        {
            if (schema["$ref"]?.GetValue<string>() is { } reference)
            {
                schema = schemas[reference[(reference.LastIndexOf('/') + 1)..]]!;
            }
            else if (schema["oneOf"] is JsonArray options)
            {
                schema = options.First(o => o!["type"]?.ToString() != "null")!;
            }
            else
            {
                return schema;
            }
        }
    }

    /// <summary>Un cuerpo con todos sus campos y valores corrientes.</summary>
    private static JsonNode? Sample(JsonNode schema, JsonNode schemas, int depth = 0)
    {
        schema = Resolve(schema, schemas);
        if (schema["enum"] is JsonArray values)
        {
            return values[0]!.DeepClone();
        }

        var type = schema["type"] is JsonArray several ? several.First(t => t!.ToString() != "null")!.ToString() : schema["type"]?.ToString();
        return depth > 5 ? null : type switch
        {
            "object" => new JsonObject((schema["properties"] as JsonObject ?? []).Select(
                p => KeyValuePair.Create(p.Key, Sample(p.Value!, schemas, depth + 1)))),
            "array" => new JsonArray(Sample(schema["items"]!, schemas, depth + 1)),
            "integer" => 1,
            "number" => 1.5,
            "boolean" => true,
            _ => schema["format"]?.ToString() switch { "date" => "2026-01-02", "date-time" => "2026-01-02T03:04:05Z", _ => "x" },
        };
    }

    /// <summary>El mismo cuerpo con una sola cosa estropeada cada vez.</summary>
    private static IEnumerable<JsonNode?> Spoiled(JsonNode? sample)
    {
        yield return sample;
        foreach (var path in Places(sample).ToList())
        {
            if (path[^1] is string)
            {
                var without = sample!.DeepClone();
                ((JsonObject)At(without, path[..^1])!).Remove((string)path[^1]);
                yield return without;
            }

            foreach (var odd in Oddities)
            {
                var changed = sample!.DeepClone();
                var parent = At(changed, path[..^1])!;
                if (path[^1] is string key)
                {
                    parent[key] = odd();
                }
                else
                {
                    parent[(int)path[^1]] = odd();
                }

                yield return changed;
            }
        }
    }

    /// <summary>Cada campo y cada elemento, como los pasos para llegar a él.</summary>
    private static IEnumerable<object[]> Places(JsonNode? node)
    {
        IEnumerable<(object Step, JsonNode? Child)> children = node switch
        {
            JsonObject fields => fields.Select(f => ((object)f.Key, f.Value)),
            JsonArray items => items.Select((item, i) => ((object)i, item)),
            _ => [],
        };
        foreach (var (step, child) in children)
        {
            yield return [step];
            foreach (var below in Places(child))
            {
                yield return [step, .. below];
            }
        }
    }

    private static JsonNode? At(JsonNode node, object[] path) =>
        path.Aggregate((JsonNode?)node, (at, step) => step is string key ? at![key] : at![(int)step]);
}
