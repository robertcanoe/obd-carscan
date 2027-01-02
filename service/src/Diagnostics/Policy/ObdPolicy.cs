using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Policy;

/// <summary>
/// Autoriza cada petición a un coche con adaptador OBD: deniega por defecto. Solo hay lecturas, dirigidas a una centralita del mapa
/// del coche, y de valores en vivo solo se piden los que ese motor ha dicho que tiene.
/// </summary>
public sealed class ObdPolicy(PolicyDocument document, CarModel model) : IRequestPolicy
{
    public PolicyDocument Document { get; } = document;

    public static ObdPolicy For(CarModel model) => new(PolicyDocument.LoadEmbeddedObd(), model);

    /// <summary>Los límites escritos en el código: el fichero de reglas solo puede estrecharlos.</summary>
    public static OperationClass? Shape(ReadOnlySpan<byte> request) =>
        ObdRequests.IsRead(request) ? OperationClass.Read : null;

    public PolicyDecision Check(byte address, ReadOnlySpan<byte> request, Addressing addressing, VariantData? variant)
    {
        if (Shape(request) is null)
        {
            return PolicyDecision.Deny("Petición desconocida.");
        }

        if (addressing == Addressing.Functional)
        {
            return PolicyDecision.Deny("En este coche se pregunta a cada centralita por separado.");
        }

        if (model.Module(address).CanId is null)
        {
            return PolicyDecision.Deny("No es una centralita de este coche.");
        }

        var bytes = request.ToArray();
        var rule = Document.Rules.FirstOrDefault(r => r.Matches(bytes) && r.Addresses?.Contains(address) != false);
        if (rule is null)
        {
            return PolicyDecision.Deny("No está en la lista de peticiones permitidas.");
        }

        return request is [0x01, .. var pids] && CheckValues(pids, variant) is { } problem
            ? PolicyDecision.Deny(problem)
            : new PolicyDecision(true, "Permitida", rule);
    }

    /// <remarks>El bastidor también: es lo que dice si el coche es el que se cree, y hace falta antes de enseñar nada.</remarks>
    public bool AllowedInMotion(byte address, ReadOnlySpan<byte> request) =>
        address == model.EngineAddress && request is [0x01, ..] or [0x09, 0x02];

    private static string? CheckValues(ReadOnlySpan<byte> pids, VariantData? variant)
    {
        // Qué valores hay y cómo está el testigo se preguntan solos y antes de conocer el motor.
        if (pids is [var only] && (ObdRequests.IsPage(only) || only == 0x01))
        {
            return null;
        }

        if (variant is null || variant.Protocol != DiagnosticProtocol.Obd)
        {
            return "Todavía no se sabe qué valores tiene este motor.";
        }

        foreach (var pid in pids)
        {
            if (!variant.Parameters.Any(p => ObdValues.Pid(p) == pid && p.Size > 0))
            {
                return $"El motor no ha dicho que tenga el valor {pid:X2}.";
            }
        }

        return null;
    }
}
