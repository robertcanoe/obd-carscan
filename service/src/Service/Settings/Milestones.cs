using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Settings;

/// <summary>Las comprobaciones del hito 2 (T-210), que se hacen en el coche y declara el usuario.</summary>
/// <param name="IntervalsMatch">Los intervalos de servicio coinciden con los del cuadro.</param>
/// <param name="LampTestMatch">Al quitar una bombilla de la matrícula el FRM la señala, y al ponerla deja de estar.</param>
/// <param name="ScanMatches">El escaneo coincide con una herramienta independiente en módulos, códigos y estado.</param>
/// <param name="EngineCodesMatch">Los códigos P de la DDE coincidieron con los de esa herramienta.</param>
public sealed record Milestone2(
    DateTimeOffset At, bool IntervalsMatch, bool LampTestMatch, bool ScanMatches, bool EngineCodesMatch)
{
    public bool Passed => IntervalsMatch && LampTestMatch && ScanMatches;
}

/// <param name="Available">Hay un cargador o fuente que mantiene 13 V o más (decisión D-7).</param>
public sealed record ChargerDeclaration(DateTimeOffset At, bool Available);

/// <summary>Hitos comprobados en el coche (sección 9 del roadmap) y datos del equipo. Los declara el usuario.</summary>
public sealed class Milestones(SettingsStore settings)
{
    private const string Hito2Key = "milestone.2";
    private const string ChargerKey = "charger";

    /// <summary>Las claves de ajustes que son declaraciones sobre este coche y esta instalación.</summary>
    public static IReadOnlyList<string> SettingKeys { get; } = [Hito2Key, ChargerKey];

    public Milestone2? Hito2 => settings.Get<Milestone2>(Hito2Key);

    public ChargerDeclaration? Charger => settings.Get<ChargerDeclaration>(ChargerKey);

    public bool Hito2Passed => Hito2?.Passed == true;

    public bool ChargerAvailable => Charger?.Available == true;

    public bool EngineCodesValidated => Hito2?.EngineCodesMatch == true;

    public void Declare(Milestone2 milestone) => settings.Set(Hito2Key, milestone);

    public void Declare(ChargerDeclaration charger) => settings.Set(ChargerKey, charger);
}
