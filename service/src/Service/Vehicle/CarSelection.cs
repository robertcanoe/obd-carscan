using ObdCarScan.Diagnostics.Vehicle;
using ObdCarScan.Service.Storage;

namespace ObdCarScan.Service.Vehicle;

/// <summary>
/// El coche con el que se trabaja: el que ha elegido el usuario o, al conectar, el que ha contestado. Todo lo que se enseña es de
/// ese; lo del otro sigue guardado aparte.
/// </summary>
public sealed class CarSelection(SettingsStore settings, LogStore log)
{
    /// <summary>Es de este ordenador: no se restaura con una copia.</summary>
    public const string SettingKey = "car.model";

    private readonly Lock _gate = new();
    private volatile CarModel? _current;

    /// <summary>Ha cambiado el coche. El segundo valor dice si lo ha reconocido la aplicación al conectar.</summary>
    public event Action<CarModel, bool>? Changed;

    public CarModel Current => _current ??= CarModel.Find(settings.Get<string>(SettingKey)) ?? CarModel.E90;

    /// <param name="recognized">Lo ha dicho el coche al contestar, y no el usuario.</param>
    /// <returns>False si ya era ese.</returns>
    public bool Select(CarModel model, bool recognized = false)
    {
        lock (_gate)
        {
            if (Current == model)
            {
                return false;
            }

            settings.Set(SettingKey, model.Id);
            _current = model;
        }

        log.Audit(recognized ? "coche reconocido" : "coche elegido", new { coche = model.Name });
        Changed?.Invoke(model, recognized);
        return true;
    }
}

/// <summary>Un coche como lo ve la interfaz.</summary>
/// <param name="Cable">Con qué se conecta: los BMW, con el cable K+DCAN; el Škoda, con un adaptador OBD.</param>
/// <param name="NeedsBmwData">Si hacen falta los datos de BMW para entender lo que dice.</param>
/// <param name="EngineName">Cómo se nombra la electrónica del motor, con su artículo: «la DDE».</param>
/// <param name="EngineAddress">En qué dirección está.</param>
/// <param name="ParticulateFilter">Si es un diésel del que se lee el filtro de partículas.</param>
/// <param name="Intervals">Si la aplicación sabe leer sus intervalos de servicio.</param>
/// <param name="Milestones">
/// Si tiene sentido declarar comprobaciones hechas en el coche: de ellas dependen los códigos P de la DDE y el borrado, que solo
/// existen en la serie E.
/// </param>
/// <param name="Unread">Qué puede quedar sin leer, o null si no falta nada que se sepa.</param>
public sealed record CarView(
    string Id, string Make, string Version, string Chassis, string Year, string Body, string Name, CableKind Cable, bool NeedsBmwData,
    string EngineName, int EngineAddress, bool ParticulateFilter, bool Intervals, bool Milestones, string? Unread)
{
    public static CarView From(CarModel model) => new(model.Id, model.Make, model.Version, model.Chassis, model.Year, model.Body,
        model.Name, model.Cable, model.NeedsBmwData, model.EngineName, model.EngineAddress, model.ParticulateFilter,
        model.IntervalModules.Count > 0, model.Protocol == DiagnosticProtocol.Kwp, model.Unread);

    public static IReadOnlyList<CarView> All { get; } = [.. CarModel.All.Select(From)];
}
