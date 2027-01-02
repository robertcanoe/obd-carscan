using System.Text.Json;
using System.Text.RegularExpressions;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Live;

public sealed record Panel(string Name, IReadOnlyList<string> Parameters);

/// <param name="Custom">False si son los paneles de serie.</param>
public sealed record PanelSet(bool Custom, IReadOnlyList<Panel> Panels)
{
    /// <summary>
    /// En OBD-II es cada motor el que dice qué valores tiene: de los paneles de serie se quita lo que este no da. Los que ha hecho el
    /// usuario se quedan como están.
    /// </summary>
    /// <param name="engine">El motor identificado, o null.</param>
    public PanelSet For(VariantData? engine) => Custom || engine is not { Protocol: DiagnosticProtocol.Obd } ? this : this with
    {
        Panels = [.. Panels.Select(p => p with { Parameters = [.. p.Parameters.Where(n => engine.Parameter(n) is not null)] })
            .Where(p => p.Parameters.Count > 0)],
    };
}

/// <summary>Paneles de la vista en vivo (T-305), los de cada coche aparte. Se guardan en orden; restaurar vuelve a los de serie.</summary>
public sealed partial class PanelStore(Database database, CarSelection cars)
{
    public const int MaximumPanels = 20;

    /// <summary>La tensión y la velocidad se leen siempre: quedan 22 huecos por petición.</summary>
    public const int MaximumParameters = 22;

    /// <summary>Los de los dos BMW: sus DDE son de la misma familia y llaman igual a esos valores.</summary>
    public static readonly IReadOnlyList<Panel> Defaults =
    [
        new("Motor",
        [
            "INMOT", "OBD_PID0D_VehV_vSens", "OBD_PID04_CoETS_rTrq", "IFPWG", "OBD_PID05_CEngDsT_tSens", "ITOEL",
            "ITLAL", "OBD_PID0F_Air_tSensTAFS", "ITUMG", "ITKRS", "IPRDR", "SPRDR", "IMEIA", "IMOAK", "IUBAT2",
            "Dspl_volFlTnkQnt",
        ]),
        new("Turbo",
        [
            "INMOT", "IPLAD", "SPLAD", "IPUMG", "ILMMG", "SLMMG", "IAAGR", "OBD_PID11_ThrVlv_rNrm", "IFPWG", "ITLAL",
            "IMEIA", "IMOAK", "OBD_PID0D_VehV_vSens",
        ]),
        new("Filtro de partículas",
        [
            "IPDIP", "IMRUP", "IMPAS", "IDSLRE", "IKMZWREG", "CoEOM_stOpModeAct", "PFltRgn_numRgn", "ISRBF", "ITAVO",
            "ITAVP1", "OBD_PID05_CEngDsT_tSens", "INMOT", "OBD_PID0D_VehV_vSens", "PCBS_lDistanceOut",
        ]),
    ];

    /// <summary>Los de un motor de gasolina con turbo, con los valores de la norma OBD-II. Cada motor da los suyos, no todos estos.</summary>
    public static readonly IReadOnlyList<Panel> PetrolDefaults =
    [
        new("Motor",
        [
            "PID_0C", "PID_0D", "PID_04", "PID_49", "PID_62", "PID_05", "PID_5C", "PID_0F", "PID_46", "PID_42", "PID_2F", "PID_5E",
        ]),
        new("Turbo y admisión",
        [
            "PID_0C", "PID_0B", "PID_33", "PID_70_BC", "PID_70_DE", "PID_72_B", "PID_72_C", "PID_11", "PID_4C", "PID_49", "PID_43",
            "PID_10", "PID_0F", "PID_77_B", "PID_0D",
        ]),
        new("Mezcla y encendido",
        [
            "PID_0C", "PID_04", "PID_06", "PID_07", "PID_24_AB", "PID_34_AB", "PID_44", "PID_15_A", "PID_0E", "PID_23", "PID_6D_DE",
            "PID_2E", "PID_3C", "PID_05",
        ]),
    ];

    public PanelSet Get()
    {
        var saved = database.Read(c => c.Query(
            "SELECT name, parameters FROM panel WHERE model = $model ORDER BY position",
            r => new Panel(r.GetString(0), JsonSerializer.Deserialize<List<string>>(r.GetString(1)) ?? []), ("$model", Model)));
        return saved.Count > 0 ? new PanelSet(true, saved)
            : new PanelSet(false, cars.Current.Cable == CableKind.Obd ? PetrolDefaults : Defaults);
    }

    /// <returns>Null, o por qué no se puede guardar.</returns>
    public string? Save(IReadOnlyList<Panel>? panels)
    {
        // Viene de un JSON: puede faltar cualquier cosa.
        if (panels is null || panels.Any(p => p?.Parameters is null || p.Parameters.Any(n => n is null)))
        {
            return "Faltan datos de algún panel.";
        }

        if (panels.Count is 0 or > MaximumPanels)
        {
            return $"Debe haber entre 1 y {MaximumPanels} paneles.";
        }

        foreach (var panel in panels)
        {
            if (string.IsNullOrWhiteSpace(panel.Name) || panel.Name.Length > 40)
            {
                return "Cada panel necesita un nombre de 40 caracteres como máximo.";
            }

            if (panel.Parameters.Count is 0 or > MaximumParameters)
            {
                return $"«{panel.Name}» debe tener entre 1 y {MaximumParameters} parámetros.";
            }

            if (panel.Parameters.Any(p => !ParameterName().IsMatch(p)))
            {
                return $"«{panel.Name}» tiene un nombre de parámetro no válido.";
            }
        }

        database.Write(c =>
        {
            c.Execute("DELETE FROM panel WHERE model = $model", ("$model", Model));
            var position = 0;
            foreach (var panel in panels)
            {
                c.Execute("INSERT INTO panel(model, name, position, parameters) VALUES ($model, $name, $position, $parameters)",
                    ("$model", Model), ("$name", panel.Name.Trim()), ("$position", position++),
                    ("$parameters", JsonSerializer.Serialize(panel.Parameters.Distinct(StringComparer.Ordinal))));
            }
        });
        return null;
    }

    public PanelSet Restore()
    {
        database.Write(c => c.Execute("DELETE FROM panel WHERE model = $model", ("$model", Model)));
        return Get();
    }

    private string Model => cars.Current.Id;

    [GeneratedRegex("^[A-Za-z0-9_.]{1,64}$")]
    private static partial Regex ParameterName();
}
