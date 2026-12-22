using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Settings;

/// <summary>La lectura guardada en la que se apoya una comprobación.</summary>
public sealed record Evidence(long ScanId, DateTimeOffset At, string Detail);

/// <summary>
/// Las comprobaciones del hito 2 (T-210): las hace el usuario en su coche y cada una se apoya en una lectura guardada de
/// ese mismo coche. Sin lectura no se puede declarar.
/// </summary>
/// <param name="Vin">El coche en el que se hicieron: en otro no valen.</param>
/// <param name="Intervals">Los intervalos de servicio coinciden con los del cuadro.</param>
/// <param name="LampTest">Al quitar una bombilla de la matrícula el FRM la señala, y al ponerla deja de estar.</param>
/// <param name="Scan">El escaneo coincide con una herramienta independiente en módulos, códigos y estado.</param>
/// <param name="EngineCodes">Los códigos P de la DDE coincidieron con los de esa herramienta.</param>
public sealed record Milestone2(
    DateTimeOffset At, string? Vin, Evidence? Intervals, Evidence? LampTest, Evidence? Scan, Evidence? EngineCodes)
{
    public bool Passed => Intervals is not null && LampTest is not null && Scan is not null;
}

/// <summary>El primer borrado comprobado en un coche (hito 3). Lo apunta la aplicación al releer, no lo declara nadie.</summary>
public sealed record Milestone3(DateTimeOffset At, string Vin, int Address);

/// <param name="Available">Hay un cargador o fuente que mantiene 13 V o más (decisión D-7).</param>
public sealed record ChargerDeclaration(DateTimeOffset At, bool Available);

/// <summary>
/// Hitos comprobados en el coche (sección 9 del roadmap) y datos del equipo. Valen para un coche concreto y en esta
/// instalación.
/// </summary>
public sealed class Milestones(SettingsStore settings, CarChecks checks)
{
    private const string Hito2Key = "milestone.2";
    private const string Hito3Key = "milestone.3";
    private const string ChargerKey = "charger";

    /// <summary>Las claves de ajustes que hablan de este coche y de esta instalación.</summary>
    public static IReadOnlyList<string> SettingKeys { get; } = [Hito2Key, Hito3Key, ChargerKey];

    /// <summary>Lo declarado para ese coche, si las lecturas en las que se apoya siguen guardadas.</summary>
    public Milestone2? Hito2(string? vin)
    {
        if (vin is null || settings.Get<Milestone2>(Hito2Key) is not { } declared || declared.Vin != vin)
        {
            return null;
        }

        Evidence? Kept(Evidence? evidence) => evidence is not null && checks.Exists(evidence, vin) ? evidence : null;
        return declared with
        {
            Intervals = Kept(declared.Intervals),
            LampTest = Kept(declared.LampTest),
            Scan = Kept(declared.Scan),
            EngineCodes = Kept(declared.EngineCodes),
        };
    }

    public Milestone3? Hito3(string? vin) =>
        vin is not null && settings.Get<Milestone3>(Hito3Key) is { } done && done.Vin == vin ? done : null;

    public ChargerDeclaration? Charger => settings.Get<ChargerDeclaration>(ChargerKey);

    public bool ChargerAvailable => Charger?.Available == true;

    /// <summary>Los códigos P de la DDE solo se enseñan en el coche en el que se contrastaron.</summary>
    public bool EngineCodesValidated(string? vin) => Hito2(vin)?.EngineCodes is not null;

    public void Declare(Milestone2 milestone) => settings.Set(Hito2Key, milestone);

    public void Declare(ChargerDeclaration charger) => settings.Set(ChargerKey, charger);

    /// <summary>Apunta el primer borrado comprobado de ese coche.</summary>
    public void FirstClear(Milestone3 milestone)
    {
        if (Hito3(milestone.Vin) is null)
        {
            settings.Set(Hito3Key, milestone);
        }
    }
}
