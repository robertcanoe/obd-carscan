using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Ports;

namespace ObdCarScan.Service.Cable;

/// <summary>En qué ha quedado una comprobación del cable.</summary>
public enum CableVerdict
{
    /// <summary>Todo lo preguntado se ha contestado y ha llegado entero.</summary>
    Good,
    /// <summary>Se ha perdido alguna respuesta suelta: se puede leer, porque la aplicación la repite.</summary>
    Occasional,
    /// <summary>Se pierden demasiadas, o alguna ha cambiado por el camino sin que se notase.</summary>
    Unreliable,
    /// <summary>El cable devuelve el eco, pero la electrónica del motor no ha contestado ni una vez.</summary>
    CarSilent,
    /// <summary>No vuelve ni el eco: el cable no tiene corriente o no funciona.</summary>
    NoEcho,
    /// <summary>No ha terminado: se canceló, se desenchufó, no se pudo abrir o el coche dejó de contestar.</summary>
    Interrupted,
}

/// <summary>Cuánto tardan las respuestas, en milisegundos, desde que se envía la petición hasta que se ha leído entera.</summary>
public sealed record CableTiming(double Minimum, double Median, double Percentile95, double Maximum)
{
    public static CableTiming? From(IReadOnlyCollection<double> durations)
    {
        if (durations.Count == 0)
        {
            return null;
        }

        var sorted = durations.Order().ToList();
        double At(double share) => Math.Round(sorted[(int)Math.Ceiling(share * sorted.Count) - 1], 1);
        return new CableTiming(Math.Round(sorted[0], 1), At(0.5), At(0.95), Math.Round(sorted[^1], 1));
    }
}

/// <summary>Una tanda de peticiones iguales.</summary>
/// <param name="Long">Con respuestas largas, de muchos valores.</param>
/// <param name="Answered">Contestadas y enteras, incluidas las rechazadas.</param>
/// <param name="Rejected">La centralita contestó que no: el cable funciona, pero la respuesta es corta.</param>
/// <param name="Silent">Con eco pero sin respuesta.</param>
/// <param name="Damaged">Llegó algo que no se puede dar por bueno: suma errónea, cortado o con otra longitud.</param>
/// <param name="Changed">
/// Llegó una respuesta distinta de las demás a una pregunta que siempre se contesta igual: la suma de comprobación, de un solo
/// byte, no lo notó.
/// </param>
/// <param name="NoEcho">Ni siquiera volvió el eco, aunque al repetirla saliera bien.</param>
public sealed record CableSeries(
    string Title, bool Long, int Planned, int Sent, int Answered, int Rejected, int Silent, int Damaged, int Changed, int NoEcho,
    CableTiming? Timing)
{
    public int Failed => Silent + Damaged + Changed + NoEcho;
}

/// <summary>Con qué cable se hizo, según lo que dice ser.</summary>
/// <param name="Firmware">El programa de un adaptador OBD. El cable K+DCAN no dice nada de sí mismo.</param>
public sealed record CableIdentity(
    string Port, string? Chip, string? UsbId, string? Revision, string? Product, string? Serial, string? Driver, int? LatencyMs,
    string? Firmware = null)
{
    public static CableIdentity From(string port, PortInfo? info, string? firmware = null) => new(
        port, info?.Chip, info?.UsbId, info?.Revision, info?.Product, info?.Serial, info?.Driver, info?.LatencyMs, firmware);
}

/// <param name="Engine">La variante de la electrónica del motor que contestó, si se reconoció.</param>
/// <param name="Problem">Por qué no ha terminado.</param>
/// <param name="Kind">Qué se ha comprobado: el cable K+DCAN o un adaptador OBD.</param>
public sealed record CableCheckResult(
    CableIdentity Cable, CableVerdict Verdict, IReadOnlyList<CableSeries> Series, string? Engine, double? Voltage, string? Problem,
    CableKind Kind = CableKind.KDcan)
{
    /// <summary>Con una respuesta perdida de cada cien o menos se puede leer: lo que falla se repite.</summary>
    private const double Tolerated = 0.01;

    public int Sent => Series.Sum(s => s.Sent);

    public int Answered => Series.Sum(s => s.Answered);

    public int Failed => Series.Sum(s => s.Failed);

    /// <summary>Lo que se puede afirmar con lo medido, y qué hacer.</summary>
    public string Summary => Verdict switch
    {
        CableVerdict.Good =>
            $"El {Thing} comunica bien: {Sent} de {Sent} peticiones contestadas y enteras. Si fallase más de una de cada {Sent / 3}, " +
            $"casi seguro que se habría visto.{OnlyShort()}",
        CableVerdict.Occasional =>
            $"El {Thing} sirve para leer, pero ha fallado en {Failed} de {Sent} peticiones ({Causes()}). La aplicación repite lo que se " +
            $"pierde. Repite la comprobación: si siempre falla alguna, prueba otro USB.{OnlyShort()}",
        CableVerdict.Unreliable =>
            $"El {Thing} no es de fiar: ha fallado en {Failed} de {Sent} peticiones ({Causes()}). Prueba otro USB y mira que esté bien " +
            $"encajado en la toma del coche. Si sigue igual, el {(Kind == CableKind.Obd ? "adaptador no es bueno" : "cable o su chip no son buenos")}.",
        CableVerdict.CarSilent when Kind == CableKind.Obd =>
            "El adaptador funciona, pero la electrónica del motor no contesta. Comprueba que el contacto está puesto y que el adaptador " +
            "está bien encajado en la toma.",
        CableVerdict.NoEcho when Kind == CableKind.Obd =>
            "Al adaptador no le llega corriente del coche. Si está solo en el USB es lo normal: enchúfalo en la toma OBD. Si ya lo está, " +
            "no hace contacto, no llegan los 12 V a la toma o está averiado.",
        CableVerdict.CarSilent =>
            "El cable tiene corriente y devuelve el eco, pero la electrónica del motor no contesta. Comprueba que el contacto está " +
            "puesto y que el interruptor del cable está en DCAN. Si las dos cosas están bien, el cable puede tener apagado su modo CAN.",
        CableVerdict.NoEcho =>
            "No vuelve nada del cable. Si está solo en el USB es lo normal: necesita los 12 V del coche. Si está en la toma OBD, no le " +
            "llegan o está averiado.",
        _ => $"La comprobación no ha terminado. {Problem}",
    };

    /// <param name="problem">Por qué no ha terminado, o null si ha terminado.</param>
    /// <param name="cut">Se perdieron dos ecos seguidos y la aplicación dio el cable por perdido.</param>
    public static CableVerdict Judge(IReadOnlyList<CableSeries> series, string? problem, bool cut = false)
    {
        var sent = series.Sum(s => s.Sent);
        if (problem is not null || sent == 0)
        {
            return CableVerdict.Interrupted;
        }

        var failed = series.Sum(s => s.Failed);
        if (failed == 0)
        {
            return CableVerdict.Good;
        }

        if (series.All(s => s.Answered == 0 && s.Damaged == 0))
        {
            return series.Any(s => s.NoEcho > 0) ? CableVerdict.NoEcho : CableVerdict.CarSilent;
        }

        return !cut && failed <= sent * Tolerated && series.All(s => s.Changed == 0)
            ? CableVerdict.Occasional
            : CableVerdict.Unreliable;
    }

    private string Thing => Kind.Word();

    private string Causes()
    {
        (int Count, string Text)[] causes =
        [
            (Series.Sum(s => s.Damaged), "dañadas"), (Series.Sum(s => s.Changed), "cambiadas por el camino"),
            (Series.Sum(s => s.Silent), "sin respuesta"), (Series.Sum(s => s.NoEcho), "sin eco"),
        ];
        return string.Join(", ", causes.Where(c => c.Count > 0).Select(c => $"{c.Count} {c.Text}"));
    }

    private string OnlyShort() => Series.Any(s => s.Long && s.Answered > s.Rejected)
        ? ""
        : " Solo se ha probado con respuestas cortas: para las largas hace falta reconocer la electrónica del motor.";
}

public sealed record StoredCableCheck(long Id, DateTimeOffset At, CableCheckResult Result);
