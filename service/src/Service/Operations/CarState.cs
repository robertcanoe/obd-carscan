using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Session;

namespace ObdCarScan.Service.Operations;

/// <summary>
/// Lo que dice la DDE del estado del coche en un momento. La tensión, la velocidad y el régimen se leen por dos caminos: un
/// cero equivocado bastaría para dar por parado un motor en marcha. Solo es del E90, el único con escrituras escritas.
/// </summary>
/// <param name="Volts">Tensión de la batería.</param>
/// <param name="SensorVolts">La misma, según el sensor y antes de corregirla.</param>
/// <param name="Ignition">Estado del borne 15 (contacto). BMW no describe sus valores: solo el 0 dice algo.</param>
public sealed record CarState(
    double Volts, double SensorVolts, double Speed, double OtherSpeed, double Rpm, double RawRpm, double Ignition)
{
    private static CarModel Car => CarModel.E90;

    private const string SensorVoltage = "IUBAT";
    private const string OtherSpeedName = "IVKMH";
    private const string RawEngineSpeed = "OBD_PID0C_Epm_nEngRaw";
    private const string Terminal15 = "T15_stRaw";

    /// <summary>Los que el usuario tiene que haber contrastado antes en su coche.</summary>
    public static IReadOnlyList<string> Validated { get; } =
        [Car.VoltageParameter, Car.SpeedParameter, Car.EngineSpeedParameter];

    /// <summary>Todos los que hacen falta: si la DDE no tiene alguno, no se escribe.</summary>
    public static IReadOnlyList<string> Parameters { get; } =
        [.. Validated, SensorVoltage, OtherSpeedName, RawEngineSpeed, Terminal15];

    public static CarState From(IEnumerable<LiveValue> values)
    {
        var read = values.ToDictionary(v => v.Parameter.Name);
        return new CarState(
            DiagnosisSession.Volts(read[Car.VoltageParameter]), DiagnosisSession.Volts(read[SensorVoltage]),
            read[Car.SpeedParameter].Value, read[OtherSpeedName].Value,
            read[Car.EngineSpeedParameter].Value, read[RawEngineSpeed].Value,
            read[Terminal15].Value);
    }
}

/// <summary>
/// Las condiciones del coche para escribir (sección 7.2), a partir de todo lo observado. Lo que falta, lo imposible y lo que
/// se contradice cuenta como que no se cumple.
/// </summary>
public static class CarConditions
{
    /// <summary>
    /// Con el motor parado, 13 V o más solo salen de un cargador o una fuente: es lo que mantiene la tensión si la centralita
    /// tarda (criterio propio y conservador).
    /// </summary>
    public const double MinimumVoltage = 13.0;

    /// <summary>Variación máxima durante la observación para considerarla estable (criterio propio).</summary>
    public const double VoltageTolerance = 0.3;

    /// <summary>Cuánto pueden diferir las dos tensiones que da la DDE (criterio propio).</summary>
    public const double VoltageAgreement = 0.5;

    private const double SpeedAgreement = 3;
    private const double RpmAgreement = 100;

    /// <param name="observed">Lo leído desde que empezó la observación, lo último al final.</param>
    /// <param name="window">Cuánto se ha observado, o null si todavía no ha terminado.</param>
    public static IReadOnlyList<OperationCondition> Evaluate(IReadOnlyList<CarState> observed, TimeSpan? window) =>
        [Speed(observed), Engine(observed), Ignition(observed), Voltage(observed, window)];

    /// <summary>La primera que no se cumple, o null.</summary>
    public static string? Unmet(CarState state) =>
        Evaluate([state], null).FirstOrDefault(c => !c.Met) is { } unmet ? unmet.Text : null;

    private static OperationCondition Speed(IReadOnlyList<CarState> observed)
    {
        const string id = "speed";
        if (observed.FirstOrDefault(s => !Within(s.Speed, 0, 300) || !Within(s.OtherSpeed, 0, 300)) is not null)
        {
            return new(id, "La DDE da una velocidad imposible: no se puede saber si el coche está parado", false);
        }

        if (observed.FirstOrDefault(s => Math.Abs(s.Speed - s.OtherSpeed) > SpeedAgreement) is { } mismatch)
        {
            return new(id, $"Las dos velocidades que da la DDE no coinciden ({mismatch.Speed:0} y {mismatch.OtherSpeed:0} km/h)", false);
        }

        return observed.Any(s => s.Speed >= 0.5 || s.OtherSpeed >= 0.5)
            ? new(id, "El coche se está moviendo", false)
            : new(id, "Coche detenido: 0 km/h", true);
    }

    private static OperationCondition Engine(IReadOnlyList<CarState> observed)
    {
        const string id = "engine";
        if (observed.FirstOrDefault(s => !Within(s.Rpm, 0, 8000) || !Within(s.RawRpm, 0, 8000)) is not null)
        {
            return new(id, "La DDE da un régimen imposible: no se puede saber si el motor está parado", false);
        }

        if (observed.FirstOrDefault(s => Math.Abs(s.Rpm - s.RawRpm) > RpmAgreement) is { } mismatch)
        {
            return new(id, $"Los dos regímenes que da la DDE no coinciden ({mismatch.Rpm:0} y {mismatch.RawRpm:0} rpm)", false);
        }

        return observed.FirstOrDefault(s => s.Rpm >= 1 || s.RawRpm >= 1) is { } running
            ? new(id, $"Motor en marcha ({Math.Max(running.Rpm, running.RawRpm):0} rpm): páralo y deja el contacto puesto", false)
            : new(id, "Motor parado: 0 rpm", true);
    }

    private static OperationCondition Ignition(IReadOnlyList<CarState> observed) => observed.Any(s => s.Ignition == 0)
        ? new("ignition", "La DDE dice que el contacto está quitado", false)
        : new("ignition", "La DDE no dice que el contacto esté quitado", true);

    private static OperationCondition Voltage(IReadOnlyList<CarState> observed, TimeSpan? window)
    {
        const string id = "voltage";
        var last = observed[^1];
        if (observed.Any(s => !Within(s.Volts, 6, 18) || !Within(s.SensorVolts, 6, 18)))
        {
            return new(id, "La DDE da una tensión imposible: no se puede comprobar la batería", false);
        }

        if (observed.FirstOrDefault(s => Math.Abs(s.Volts - s.SensorVolts) > VoltageAgreement) is { } mismatch)
        {
            return new(id, $"Las dos tensiones que da la DDE no coinciden ({Volts(mismatch.Volts)} y {Volts(mismatch.SensorVolts)} V)", false);
        }

        if (observed.Min(s => s.Volts) is var lowest && lowest < MinimumVoltage)
        {
            return new(id, $"Batería a {Volts(lowest)} V: hacen falta {Volts(MinimumVoltage)} V o más, con un cargador conectado", false);
        }

        var spread = observed.Max(s => s.Volts) - lowest;
        return spread > VoltageTolerance
            ? new(id, $"Tensión inestable: ha variado {Volts(spread)} V", false)
            : new(id, window is { } time
                ? $"Batería a {Volts(last.Volts)} V, estable {time.TotalSeconds:0} s"
                : $"Batería a {Volts(last.Volts)} V", true);
    }

    /// <summary>Un valor no finito tampoco está dentro.</summary>
    private static bool Within(double value, double minimum, double maximum) => value >= minimum && value <= maximum;

    private static string Volts(double value) => value.ToString("0.0#", SpanishCulture.Value);
}
