using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Faults;

public enum SeverityLevel
{
    Info = 0,
    Low = 1,
    Medium = 2,
    High = 3,
}

public sealed record Severity(SeverityLevel Level, string Reason);

public sealed record SeverityRuleLine(SeverityLevel Level, string Description);

/// <summary>
/// Gravedad de una avería (F-06). Es orientativa y propia: se calcula solo con el estado, si puede encender un testigo y
/// la frecuencia que envía la centralita, y la regla se muestra al usuario tal cual.
/// </summary>
public static class SeverityRule
{
    public const int FrequentFrom = 5;

    public static IReadOnlyList<SeverityRuleLine> Explanation { get; } =
    [
        new(SeverityLevel.High, "Presente y confirmada, de las que encienden un testigo."),
        new(SeverityLevel.Medium,
            $"De las que encienden un testigo; o presente y confirmada; o guardada o pendiente con {FrequentFrom} apariciones o más."),
        new(SeverityLevel.Low, $"Guardada o pendiente, de las que no encienden testigo y con menos de {FrequentFrom} apariciones (o sin dato)."),
        new(SeverityLevel.Info, "Registrada sin haberse producido, de las que no encienden testigo."),
    ];

    public static Severity Evaluate(FaultStatus status, int? frequency)
    {
        var presence = status.Presence;
        if (presence == FaultPresence.Active && status.WarningLamp)
        {
            return new Severity(SeverityLevel.High, "Presente, y es de las que encienden un testigo");
        }

        if (status.WarningLamp)
        {
            return new Severity(SeverityLevel.Medium, "Es de las que encienden un testigo");
        }

        if (presence == FaultPresence.Active)
        {
            return new Severity(SeverityLevel.Medium, "Presente ahora");
        }

        if (presence is FaultPresence.Stored or FaultPresence.Pending)
        {
            return frequency >= FrequentFrom
                ? new Severity(SeverityLevel.Medium, "Se repite")
                : new Severity(SeverityLevel.Low,
                    presence == FaultPresence.Pending ? "Pendiente de confirmar" : "No presente ahora");
        }

        return new Severity(SeverityLevel.Info, "Sin haberse producido");
    }
}
