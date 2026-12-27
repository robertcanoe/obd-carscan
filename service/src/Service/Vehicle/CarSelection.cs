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
/// <param name="Intervals">Si la aplicación sabe leer sus intervalos de servicio.</param>
/// <param name="Milestones">
/// Si tiene sentido declarar comprobaciones hechas en el coche: de ellas dependen los códigos P de la DDE y el borrado, que solo
/// existen en la serie E.
/// </param>
public sealed record CarView(
    string Id, string Version, string Chassis, string Year, string Body, string Name, bool Intervals, bool Milestones)
{
    public static CarView From(CarModel model) => new(model.Id, model.Version, model.Chassis, model.Year, model.Body, model.Name,
        model.IntervalModules.Count > 0, model.Protocol == DiagnosticProtocol.Kwp);

    public static IReadOnlyList<CarView> All { get; } = [.. CarModel.All.Select(From)];
}
