using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Service.Api;

/// <summary>
/// Carpeta opcional con ficheros de BMW (T-107). Hoy no se usan: solo se enumera qué faltaría para las
/// funciones que dependen de ellos.
/// </summary>
public static class BmwFiles
{
    public static IReadOnlyList<string>? Missing(string? folder, ProfileStore? profile, IEnumerable<string> sgbds)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return null;
        }

        var present = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = sgbds.Select(s => s + ".prg").Append("T_PCOD.prg").Append("D_MOTOR.grp").Append("D_CAS.grp")
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return wanted.Where(f => !present.Contains(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
