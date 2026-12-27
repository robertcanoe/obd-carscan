using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Service.Realtime;
using ObdCarScan.Service.Session;
using ObdCarScan.Service.Storage;
using ObdCarScan.Service.Telemetry;
using ObdCarScan.Service.Vehicle;

namespace ObdCarScan.Service.Live;

/// <summary>Límites que pones tú, para cada coche los suyos. La aplicación no trae ninguno ni inventa los de BMW (T-307).</summary>
public sealed record Threshold(string Parameter, double? Minimum, double? Maximum);

public sealed class ThresholdStore(Database database, CarSelection cars)
{
    public const int Maximum = 100;

    public IReadOnlyList<Threshold> List() => database.Read(c => c.Query(
        "SELECT parameter, minimum, maximum FROM threshold WHERE model = $model ORDER BY parameter",
        r => new Threshold(r.GetString(0), r.IsDBNull(1) ? null : r.GetDouble(1), r.IsDBNull(2) ? null : r.GetDouble(2)),
        ("$model", cars.Current.Id)));

    /// <returns>Null, o por qué no se puede guardar.</returns>
    public string? Replace(IReadOnlyList<Threshold>? thresholds)
    {
        // Viene de un JSON: puede faltar cualquier cosa.
        if (thresholds is null || thresholds.Any(t => t is null))
        {
            return "Faltan los datos de algún límite.";
        }

        if (thresholds.Count > Maximum)
        {
            return $"Como máximo {Maximum} límites.";
        }

        foreach (var t in thresholds)
        {
            if (string.IsNullOrWhiteSpace(t.Parameter) || t.Parameter.Length > 64 || (t.Minimum is null && t.Maximum is null)
                || t.Minimum is { } min && !double.IsFinite(min) || t.Maximum is { } max && !double.IsFinite(max)
                || t.Minimum > t.Maximum)
            {
                return $"El límite de «{t.Parameter}» no es válido.";
            }
        }

        if (thresholds.Select(t => t.Parameter).Distinct(StringComparer.Ordinal).Count() != thresholds.Count)
        {
            return "Hay un parámetro repetido.";
        }

        database.Write(c =>
        {
            c.Execute("DELETE FROM threshold WHERE model = $model", ("$model", cars.Current.Id));
            foreach (var t in thresholds)
            {
                c.Execute("INSERT INTO threshold(model, parameter, minimum, maximum) VALUES ($model, $p, $min, $max)",
                    ("$model", cars.Current.Id), ("$p", t.Parameter), ("$min", t.Minimum), ("$max", t.Maximum));
            }
        });
        return null;
    }
}

/// <param name="Label">Nombre legible del parámetro.</param>
/// <param name="Kind"><c>min</c> o <c>max</c>.</param>
public sealed record ThresholdAlert(
    DateTimeOffset At, string Parameter, string Label, string Kind, double Value, double Limit);

/// <summary>
/// Vigila los límites mientras se lee. Avisa al salir de ellos (dos muestras seguidas, para no saltar con
/// un valor suelto) y no vuelve a avisar hasta que el valor lleve 5 s dentro.
/// </summary>
public sealed class ThresholdMonitor(
    ThresholdStore store, ClientHub hub, RecordingService recordings, DiagnosisSession session) : ITelemetrySink
{
    private static readonly TimeSpan Rearm = TimeSpan.FromSeconds(5);

    private sealed class State
    {
        public int Outside;
        public bool Alerted;
        public DateTimeOffset InsideSince;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<(string, string), State> _states = [];
    private IReadOnlyList<Threshold>? _thresholds;

    public bool KeepsReading => false;

    /// <summary>Para volver a leer los límites después de cambiarlos.</summary>
    public void Reload()
    {
        lock (_gate)
        {
            _thresholds = null;
            _states.Clear();
        }
    }

    public void Sample(TelemetrySample sample)
    {
        var alerts = new List<ThresholdAlert>();
        lock (_gate)
        {
            _thresholds ??= store.List();
            foreach (var threshold in _thresholds)
            {
                if (!sample.Values.TryGetValue(threshold.Parameter, out var value))
                {
                    continue;
                }

                Check(sample.At, threshold.Parameter, "min", value, threshold.Minimum, value < threshold.Minimum, alerts);
                Check(sample.At, threshold.Parameter, "max", value, threshold.Maximum, value > threshold.Maximum, alerts);
            }
        }

        foreach (var alert in alerts)
        {
            var named = alert with { Label = Label(alert.Parameter) };
            hub.Publish("alert", named);
            recordings.Mark($"Aviso: {named.Label} {(alert.Kind == "min" ? "por debajo de" : "por encima de")} " +
                alert.Limit.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private string Label(string name) =>
        session.VariantAt(KwpRequests.EngineAddress) is { } engine && engine.Parameter(name) is { } parameter
            ? CatalogService.Label(engine, parameter)
            : name;

    private void Check(
        DateTimeOffset at, string parameter, string kind, double value, double? limit, bool outside,
        List<ThresholdAlert> alerts)
    {
        if (limit is not { } bound)
        {
            return;
        }

        if (!_states.TryGetValue((parameter, kind), out var state))
        {
            _states[(parameter, kind)] = state = new State();
        }

        if (outside)
        {
            state.InsideSince = default;
            if (++state.Outside >= 2 && !state.Alerted)
            {
                state.Alerted = true;
                alerts.Add(new ThresholdAlert(at, parameter, parameter, kind, value, bound));
            }

            return;
        }

        state.Outside = 0;
        if (state.InsideSince == default)
        {
            state.InsideSince = at;
        }
        else if (at - state.InsideSince >= Rearm)
        {
            state.Alerted = false;
        }
    }
}
