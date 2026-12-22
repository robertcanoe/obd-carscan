using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Settings;

/// <param name="EngineCodesMatch">Los códigos P de la DDE coincidieron con la herramienta independiente.</param>
public sealed record Milestone2(DateTimeOffset At, bool EngineCodesMatch);

/// <summary>Hitos comprobados en el coche (sección 9 del roadmap). Los declara el usuario.</summary>
public sealed class Milestones(SettingsStore settings)
{
    private const string Hito2Key = "milestone.2";

    public Milestone2? Hito2 => settings.Get<Milestone2>(Hito2Key);

    public bool EngineCodesValidated => Hito2?.EngineCodesMatch == true;
}
