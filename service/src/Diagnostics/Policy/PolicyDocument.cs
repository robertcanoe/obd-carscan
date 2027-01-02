using System.Globalization;
using System.Text.Json;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Policy;

/// <summary>Una petición permitida.</summary>
/// <param name="Pattern">Bytes en hexadecimal; <c>??</c> es un byte cualquiera y <c>*</c> al final, uno o más.</param>
/// <param name="Addresses">Direcciones permitidas; null, todas.</param>
/// <param name="AllowFunctional">Se puede preguntar a todas las centralitas a la vez.</param>
public sealed record PolicyRule(
    string Id,
    string Title,
    OperationClass Class,
    IReadOnlyList<int?> Pattern,
    bool OpenEnded,
    IReadOnlyList<byte>? Addresses,
    bool AllowFunctional)
{
    public bool Matches(ReadOnlySpan<byte> request)
    {
        if (OpenEnded ? request.Length <= Pattern.Count : request.Length != Pattern.Count)
        {
            return false;
        }

        for (var i = 0; i < Pattern.Count; i++)
        {
            if (Pattern[i] is int expected && request[i] != expected)
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>La clase de una petición según los límites escritos en el código, o null si la aplicación no la envía.</summary>
public delegate OperationClass? RequestShape(ReadOnlySpan<byte> request);

/// <summary>Las reglas cargadas y las que se descartaron por incumplir los límites del código.</summary>
/// <param name="DocumentedVariants">
/// Variante → huella de las tablas en las que se comprobó que BMW documenta el borrado. No dice que se haya probado en un
/// coche.
/// </param>
public sealed record PolicyDocument(
    IReadOnlyList<PolicyRule> Rules,
    IReadOnlyDictionary<string, string> DocumentedVariants,
    IReadOnlyList<string> Discarded)
{
    /// <summary>La de los BMW, que viaja dentro del ensamblado.</summary>
    public static PolicyDocument LoadEmbedded() => Parse(Read("policy/database-source.json"));

    /// <summary>La de los coches con adaptador OBD.</summary>
    public static PolicyDocument LoadEmbeddedObd() => Parse(Read("policy/obd.json"), ObdPolicy.Shape);

    private static string Read(string resource)
    {
        using var stream = typeof(PolicyDocument).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Falta {resource} en el ensamblado.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <param name="shape">Los límites del código; por defecto, los de los BMW.</param>
    public static PolicyDocument Parse(string json, RequestShape? shape = null)
    {
        shape ??= HardLimits.Shape;
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.GetProperty("version").GetInt32() != 1)
        {
            throw new InvalidDataException("Versión de la política no admitida.");
        }

        var rules = new List<PolicyRule>();
        var discarded = new List<string>();
        foreach (var element in root.GetProperty("rules").EnumerateArray())
        {
            var id = element.GetProperty("id").GetString()!;
            if (TryReadRule(element, id, shape, out var rule, out var reason))
            {
                rules.Add(rule!);
            }
            else
            {
                discarded.Add($"{id}: {reason}");
            }
        }

        var documented = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetProperty("documentedVariants", out var variants))
        {
            foreach (var property in variants.EnumerateObject().Where(p => p.Name != "comment"))
            {
                documented[property.Name] = property.Value.GetString()!;
            }
        }

        return new PolicyDocument(rules, documented, discarded);
    }

    private static bool TryReadRule(
        JsonElement element, string id, RequestShape shapeOf, out PolicyRule? rule, out string? reason)
    {
        rule = null;
        var job = element.TryGetProperty("job", out var j) ? j.GetString() : null;
        var arguments = element.TryGetProperty("arguments", out var a)
            ? a.EnumerateArray().Select(x => x.GetString()!).ToList()
            : null;
        if (job is not null && HardLimits.IsProhibitedJob(job, arguments))
        {
            reason = $"el trabajo {job} está prohibido";
            return false;
        }

        var operationClass = (OperationClass)element.GetProperty("class").GetInt32();
        var tokens = element.GetProperty("request").GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var openEnded = tokens is [.., "*"];
        var pattern = tokens.Take(openEnded ? tokens.Length - 1 : tokens.Length)
            .Select(t => t == "??" ? (int?)null : byte.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
            .ToList();
        var addresses = element.TryGetProperty("addresses", out var list)
            ? list.EnumerateArray()
                .Select(x => byte.Parse(x.GetString()!, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                .ToList()
            : null;
        var functional = element.TryGetProperty("addressing", out var addressing) && addressing.GetString() == "any";

        // Una regla solo se acepta si todo lo que describe cabe dentro de los límites del código.
        var sample = pattern.Select(b => (byte)(b ?? 0)).Concat(openEnded ? new byte[2] : []).ToArray();
        // «Un dato en vivo» solo cabe en el tramo de las medidas: se comprueba con uno de dentro.
        var shape = shapeOf(pattern is [0x22, null, null] ? [0x22, 0x40, 0x00] : sample);
        if (shape is null || pattern.Count == 0 || pattern[0] is null)
        {
            reason = "describe una petición que la aplicación no envía";
            return false;
        }

        if (shape != operationClass)
        {
            reason = $"la petición es de clase {(int)shape}, no {(int)operationClass}";
            return false;
        }

        if (operationClass != OperationClass.Read
            && (functional || addresses is null || !addresses.All(HardLimits.Writable.Contains)))
        {
            reason = "una escritura exige direcciones concretas, de las que el código admite";
            return false;
        }

        if (functional && (openEnded || pattern.Contains(null) || !Answers.IsIdentification(sample)))
        {
            reason = "solo la identificación se pregunta a todas las centralitas a la vez";
            return false;
        }

        rule = new PolicyRule(id, element.GetProperty("title").GetString()!, operationClass, pattern, openEnded,
            addresses, functional);
        reason = null;
        return true;
    }
}
