using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Service.Api;

/// <summary>
/// Carpeta opcional con ficheros de BMW (T-107). Hoy no se usan: solo se enumera qué faltaría para las
/// funciones que dependen de ellos.
/// </summary>
public static class BmwFiles
{
    public static IReadOnlyList<string>? Missing(string? folder, CarModel model, IEnumerable<string> sgbds)
    {
        if (!model.NeedsBmwData || string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return null;
        }

        var present = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetFileName(f))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // Los ficheros de grupo de cada generación se llaman de otra manera.
        var groups = model.Protocol == DiagnosticProtocol.Uds
            ? new[] { "G_MOTOR.grp", "G_CAS.grp" }
            : ["T_PCOD.prg", "D_MOTOR.grp", "D_CAS.grp"];
        var wanted = sgbds.Select(s => s + ".prg").Concat(groups)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        return wanted.Where(f => !present.Contains(f)).Order(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
