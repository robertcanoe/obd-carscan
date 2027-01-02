using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Policy;

public sealed record PolicyDecision(bool Allowed, string Reason, PolicyRule? Rule = null)
{
    public static PolicyDecision Deny(string reason) => new(false, reason);
}

/// <summary>Quién decide qué se le puede preguntar a un coche.</summary>
public interface IRequestPolicy
{
    PolicyDecision Check(byte address, ReadOnlySpan<byte> request, Addressing addressing, VariantData? variant);

    /// <summary>
    /// Identificar la electrónica del motor y leer sus valores: lo que hace falta para saber si el coche se mueve, y lo único que se
    /// pregunta en marcha.
    /// </summary>
    bool AllowedInMotion(byte address, ReadOnlySpan<byte> request);
}

/// <summary>
/// Autoriza cada petición a un BMW antes de que llegue al cable: deniega por defecto. Comprueba la forma de la
/// petición, las reglas, la dirección, los argumentos y la variante.
/// </summary>
/// <param name="simulatedCable">
/// Con el cable simulado no hay ninguna centralita que dañar: no se exige que las tablas sean las que se comprobaron
/// (así se puede probar una escritura con datos inventados). Los demás límites se aplican igual.
/// </param>
public sealed class OperationPolicy(PolicyDocument document, bool simulatedCable = false) : IRequestPolicy
{
    public static TimeSpan GrantLifetime { get; } = TimeSpan.FromSeconds(60);

    public PolicyDocument Document { get; } = document;

    public static OperationPolicy Default(bool simulatedCable = false) => new(PolicyDocument.LoadEmbedded(), simulatedCable);

    public PolicyDecision Check(byte address, ReadOnlySpan<byte> request, Addressing addressing, VariantData? variant)
    {
        var shape = HardLimits.Shape(request);
        if (shape is null)
        {
            return PolicyDecision.Deny("Petición desconocida.");
        }

        if (shape != OperationClass.Read
            && (addressing == Addressing.Functional || !HardLimits.Writable.Contains(address)))
        {
            return PolicyDecision.Deny("En este módulo no se escribe.");
        }

        var bytes = request.ToArray();
        var rule = Document.Rules.FirstOrDefault(r => r.Matches(bytes)
            && (addressing == Addressing.Physical
                ? r.Addresses is null || r.Addresses.Contains(address)
                : r.AllowFunctional));
        if (rule is null)
        {
            return PolicyDecision.Deny("No está en la lista de peticiones permitidas.");
        }

        var live = request is [0x2C, 0x10, _, ..] ? request[2..]
            : request is [0x22, var high, _] && UdsRequests.IsMeasurement(high) ? request[1..]
            : [];
        var protocol = request[0] == 0x2C ? DiagnosticProtocol.Kwp : DiagnosticProtocol.Uds;
        if (!live.IsEmpty && CheckLiveParameters(live, variant, protocol) is { } problem)
        {
            return PolicyDecision.Deny(problem);
        }

        if (rule.Class != OperationClass.Read)
        {
            if (variant is null || variant.IsImmature)
            {
                return PolicyDecision.Deny("Para escribir hace falta una variante identificada y madura.");
            }

            if (!variant.Documents(DocumentedServices.ClearAllFaults))
            {
                return PolicyDecision.Deny($"BMW no documenta cómo borrar todas las averías de {variant.Sgbd}: solo lectura.");
            }

            if (!IsDocumented(variant))
            {
                return PolicyDecision.Deny($"Las tablas de {variant.Sgbd} no son las que se comprobaron: solo lectura.");
            }
        }

        return new PolicyDecision(true, "Permitida", rule);
    }

    public bool AllowedInMotion(byte address, ReadOnlySpan<byte> request) =>
        address == KwpRequests.EngineAddress
        && (Answers.IsIdentification(request) || request is [0x2C, 0x10, ..]
            || (request is [0x22, var high, _] && UdsRequests.IsMeasurement(high)));

    /// <summary>Si sus tablas son, byte a byte, las que se comprobaron para poder escribir.</summary>
    public bool IsDocumented(VariantData variant) => simulatedCable
        || (Document.DocumentedVariants.TryGetValue(variant.Sgbd, out var known)
            && string.Equals(known, variant.Fingerprint, StringComparison.Ordinal));

    private static string? CheckLiveParameters(ReadOnlySpan<byte> ids, VariantData? variant, DiagnosticProtocol protocol)
    {
        if (variant is null || variant.IsImmature || variant.Protocol != protocol)
        {
            return "Sin una variante identificada y madura no hay catálogo de parámetros.";
        }

        if (ids.Length / 2 > KwpRequests.MaxLiveParameters)
        {
            return $"Como máximo {KwpRequests.MaxLiveParameters} parámetros por petición.";
        }

        for (var i = 0; i < ids.Length; i += 2)
        {
            var id = (ushort)((ids[i] << 8) | ids[i + 1]);
            if (!variant.Parameters.Any(p => p.Id == id && p.Size > 0))
            {
                return $"El parámetro 0x{id:X4} no está en el catálogo de {variant.Sgbd}.";
            }
        }

        return null;
    }

    /// <summary>
    /// Autorización de un solo uso para una escritura concreta. La usa solo el marco de operaciones,
    /// después de la confirmación del usuario.
    /// </summary>
    public OperationGrant? TryGrant(
        byte address, ReadOnlySpan<byte> request, VariantData? variant, DateTimeOffset now, out PolicyDecision decision)
    {
        decision = Check(address, request, Addressing.Physical, variant);
        if (!decision.Allowed)
        {
            return null;
        }

        if (decision.Rule!.Class == OperationClass.Read)
        {
            decision = PolicyDecision.Deny("Las lecturas no necesitan autorización.");
            return null;
        }

        return new OperationGrant(address, request.ToArray(), now + GrantLifetime);
    }
}

/// <summary>Permiso para enviar una escritura exactamente una vez y antes de que caduque.</summary>
public sealed class OperationGrant
{
    private int _used;

    internal OperationGrant(byte address, byte[] request, DateTimeOffset expiresAt)
    {
        Address = address;
        Request = request;
        ExpiresAt = expiresAt;
    }

    public byte Address { get; }

    public IReadOnlyList<byte> Request { get; }

    public DateTimeOffset ExpiresAt { get; }

    internal bool TryConsume(DateTimeOffset now) => now <= ExpiresAt && Interlocked.Exchange(ref _used, 1) == 0;
}
