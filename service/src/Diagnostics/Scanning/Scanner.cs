using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Scanning;

/// <summary>
/// Lee el coche módulo a módulo. Es un iterador: entrega el progreso después de cada petición para que
/// el trabajador pueda atender antes algo más prioritario o cancelar. A cada módulo solo se le pide lo que sus tablas
/// documentan para su variante.
/// </summary>
/// <param name="tables">Con qué se interpreta lo que digan; null si todavía no hay datos de BMW.</param>
public sealed class Scanner(IDiagnosisSource source, CarModel model, IVariantTables? tables, TimeProvider? time = null)
{
    private const string NotRead = "No se llegaron a leer sus averías.";
    private const string NotRecognized = "No se ha pedido: sin una variante reconocida no se sabe qué admite.";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<ModuleScan> _modules = [];
    private DateTimeOffset _started;
    private string? _problem;
    private string? _vin;
    private bool _vinAsked;
    private int? _odometer;
    private FilterReading? _filter;
    private IReadOnlyList<byte>? _scope;

    public ScanResult? Result { get; private set; }

    /// <param name="known">
    /// Módulos vistos antes en el coche con ese bastidor (o, si no se pudo leer, en el último): si no contestan, se dice.
    /// </param>
    /// <param name="only">Para reintentar módulos concretos, sin buscar los demás.</param>
    public IEnumerable<ScanProgress> Run(
        Func<string?, IReadOnlyCollection<byte>> known, IReadOnlyCollection<byte>? only = null)
    {
        _started = _time.GetUtcNow();
        var replies = new Dictionary<byte, ModuleReply>();
        if (only is null)
        {
            var discovery = source.Discover();
            yield return new ScanProgress(0, 0, null, "Buscando centralitas");
            if (discovery.CableFailure)
            {
                Finish(complete: false, discovery.Problem);
                yield break;
            }

            _problem = discovery.Problem;
            replies = (discovery.Value ?? []).ToDictionary(r => r.Address);
            if (replies.Count == 0)
            {
                // Que nadie conteste a la búsqueda inicial no significa que no estén: se les pregunta de una en una. Pero
                // si tampoco contestan ni el motor ni la pasarela, el coche duerme, y no se insiste con las demás.
                foreach (var address in model.Sentinels)
                {
                    var identification = source.Identify(address);
                    replies[address] = new ModuleReply(address, identification);
                    yield return new ScanProgress(0, 0, address, "Buscando centralitas");
                    if (identification.CableFailure)
                    {
                        Finish(complete: false, identification.Problem);
                        yield break;
                    }
                }

                if (replies.Values.All(r => r.Identification.Status == ResultStatus.NoResponse))
                {
                    Finish(complete: false, "No contesta ninguna centralita. Comprueba que el contacto está puesto.");
                    yield break;
                }
            }

        }
        else
        {
            _scope = [.. only.Distinct().Order()];
            yield return new ScanProgress(0, _scope.Count, null, "Reintentando");
        }

        // Lo primero es saber de qué coche son los datos: así consta aunque el escaneo se corte.
        if (replies.GetValueOrDefault(model.VinAddress)?.Identification.Status == ResultStatus.Ok
            || (only is not null && known(null).Contains(model.VinAddress)))
        {
            var stop = ReadVin();
            yield return new ScanProgress(0, _scope?.Count ?? 0, model.VinAddress, "Bastidor");
            if (stop is not null)
            {
                Finish(complete: false, stop);
                yield break;
            }
        }

        var knownAddresses = known(_vin);
        var addresses = _scope ?? replies.Keys
            .Union(model.Modules.Where(m => m.Presence != ModulePresence.Rare).Select(m => m.Address))
            .Union(knownAddresses)
            .Order()
            .ToList();

        for (var index = 0; index < addresses.Count; index++)
        {
            var address = addresses[index];
            var name = model.Module(address).ShortName;
            ScanProgress Progress(string step) => new(index + 1, addresses.Count, address, $"{name}: {step}");

            var identification = replies.TryGetValue(address, out var reply)
                ? reply.Identification
                : source.Identify(address, once: model.Module(address).Presence == ModulePresence.Optional
                    && !knownAddresses.Contains(address));
            if (reply is null)
            {
                yield return Progress("identificación");
            }

            if (identification.CableFailure)
            {
                Finish(complete: false, identification.Problem);
                yield break;
            }

            // El módulo queda anotado en cuanto se identifica: si el escaneo se corta, se sabe que
            // sus averías no se llegaron a leer (nunca parece que no tenga).
            var module = Identify(address, identification) with
            {
                FaultsStatus = ResultStatus.NoResponse,
                FaultsProblem = NotRead,
                InfoStatus = ResultStatus.NoResponse,
            };
            var slot = _modules.Count;
            _modules.Add(module);
            if (identification.Status == ResultStatus.NoResponse)
            {
                if (only is null && !model.Module(address).Core && !knownAddresses.Contains(address))
                {
                    _modules[slot] = module with
                    {
                        Status = ResultStatus.NotInstalled,
                        Problem = "No contesta: puede que tu coche no lo lleve.",
                        FaultsProblem = null,
                    };
                }

                continue;
            }

            if (address == model.VinAddress && !_vinAsked)
            {
                var stop = ReadVin();
                yield return Progress("bastidor");
                if (stop is not null)
                {
                    Finish(complete: false, stop);
                    yield break;
                }
            }

            var variant = VariantOf(module);
            var faults = source.ReadFaults(address);
            _modules[slot] = module = module with
            {
                FaultsStatus = faults.Status,
                FaultsProblem = faults.Problem,
                Faults = faults.IsOk
                    ? faults.Value!.Select(f => new ScannedFault(f.Code, f.Status.Raw)
                    {
                        DetailStatus = ResultStatus.NoResponse,
                        DetailProblem = "El detalle no se llegó a leer.",
                    }).ToList()
                    : null,
            };
            if (faults.CableFailure)
            {
                Finish(complete: false, faults.Problem);
                yield break;
            }

            yield return Progress("averías");
            if (faults.IsOk)
            {
                var scanned = module.Faults!.ToList();
                for (var i = 0; i < faults.Value!.Count; i++)
                {
                    var fault = faults.Value[i];
                    if (variant?.Documents(DocumentedServices.FaultDetail) != true)
                    {
                        scanned[i] = new ScannedFault(fault.Code, fault.Status.Raw)
                        {
                            DetailStatus = ResultStatus.NotRequested,
                            DetailProblem = NotRecognized,
                        };
                        _modules[slot] = module = module with { Faults = [.. scanned] };
                        continue;
                    }

                    scanned[i] = ReadDetail(address, fault, variant, out var cable);
                    _modules[slot] = module = module with { Faults = [.. scanned] };
                    if (cable)
                    {
                        Finish(complete: false, scanned[i].DetailProblem);
                        yield break;
                    }

                    yield return Progress($"detalle {model.FaultCode(address, fault.Code)}");
                }
            }

            if (variant?.Documents(DocumentedServices.InfoMemory) == true)
            {
                var info = source.ReadInfoMemory(address);
                _modules[slot] = module = module with { InfoStatus = info.Status, Info = info.IsOk ? info.Value : null };
                if (info.CableFailure)
                {
                    Finish(complete: false, info.Problem);
                    yield break;
                }

                yield return Progress("memoria de información");
            }
            else
            {
                _modules[slot] = module = module with { InfoStatus = ResultStatus.NotRequested };
            }

            if (model.IntervalModules.Contains(address))
            {
                if (variant?.Documents(DocumentedServices.ServiceIntervals) != true)
                {
                    _modules[slot] = module with
                    {
                        IntervalsStatus = ResultStatus.NotRequested,
                        IntervalsProblem = NotRecognized,
                    };
                    continue;
                }

                var intervals = source.ReadServiceIntervals(address);
                _modules[slot] = module with
                {
                    IntervalsStatus = intervals.Status,
                    IntervalsProblem = intervals.Problem,
                    Intervals = intervals.IsOk ? intervals.Value : null,
                };
                if (intervals.CableFailure)
                {
                    Finish(complete: false, intervals.Problem);
                    yield break;
                }

                yield return Progress("intervalos de servicio");
            }
        }

        if (OdometerFor(_modules) is { } odometer)
        {
            var values = source.ReadEngineValues([odometer], define: true);
            _odometer = values.IsOk ? (int)Math.Round(values.Value![0].Value) : null;
            yield return new ScanProgress(addresses.Count, addresses.Count, model.EngineAddress, "Kilometraje");
        }

        if (FilterFor(_modules) is var (sgbd, filter))
        {
            var values = source.ReadEngineValues(filter, define: true);
            _filter = new FilterReading(
                sgbd,
                values.IsOk
                    ? values.Value!.Select(v => new VehicleReading(v.Parameter.Name, v.Value, Units.Display(v.Parameter.Unit))).ToList()
                    : [],
                values.IsOk ? null : values.Problem ?? "La DDE no ha contestado a la lectura del filtro.");
            yield return new ScanProgress(addresses.Count, addresses.Count, model.EngineAddress, "Filtro de partículas");
        }

        Finish(complete: true, _problem);
    }

    /// <summary>Guarda lo leído hasta el momento (también si se cancela a medias).</summary>
    public ScanResult Finish(bool complete, string? problem)
    {
        Result = new ScanResult
        {
            Model = model,
            StartedAt = _started,
            FinishedAt = _time.GetUtcNow(),
            Complete = complete,
            Problem = problem,
            Modules = [.. _modules],
            Scope = _scope,
            Vin = _vin,
            OdometerKm = _odometer,
            Filter = _filter,
        };
        return Result;
    }

    /// <returns>Por qué no se puede seguir leyendo, o null. Que el coche no dé su bastidor no lo impide.</returns>
    private string? ReadVin()
    {
        _vinAsked = true;
        var vin = source.ReadVin();
        _vin = vin.IsOk ? vin.Value : null;
        if (_vin is null || model.Accepts(_vin))
        {
            return vin.CableFailure ? vin.Problem : null;
        }

        // Lo leído es de otro coche: no se guarda nada.
        _vin = null;
        _modules.Clear();
        return model.NotThisCar;
    }

    private ModuleScan Identify(byte address, SourceResult<Identification> identification)
    {
        var module = new ModuleScan(address)
        {
            Protocol = model.ProtocolOf(address),
            Status = identification.Status,
            Problem = identification.Problem,
            Identification = identification.Value,
            RawIdentification = identification.Raw,
        };

        // Contestó algo que no se reconoce: es un módulo «no identificado», no un error de lectura.
        if (identification.Status == ResultStatus.CommError && identification.Raw is not null)
        {
            module = module with { Status = ResultStatus.Ok };
        }

        if (identification.Value is not { } id || tables?.Recognize(address, id) is not { } sgbd)
        {
            return module;
        }

        var variant = tables.Variant(sgbd, id);
        return module with { Sgbd = variant?.Sgbd, Immature = variant?.IsImmature ?? false };
    }

    private VariantData? VariantOf(ModuleScan module) =>
        module.Sgbd is { } sgbd ? tables?.Variant(sgbd, module.Identification) : null;

    private ScannedFault ReadDetail(byte address, FaultEntry fault, VariantData variant, out bool cableFailure)
    {
        // Con tablas inmaduras el detalle se pide igual, pero solo se guarda en bruto.
        var reliable = variant.IsImmature ? null : variant;
        var result = source.ReadFaultDetail(address, fault.Code, reliable);
        cableFailure = result.CableFailure;
        return new ScannedFault(fault.Code, fault.Status.Raw)
        {
            DetailStatus = result.Status,
            DetailProblem = result.IsOk && reliable is null ? "Sin variante fiable: se muestra en bruto." : result.Problem,
            Detail = result.Value,
            RawDetail = result.Raw,
        };
    }

    private (string Sgbd, IReadOnlyList<ParameterDefinition> Parameters)? FilterFor(IEnumerable<ModuleScan> modules)
    {
        if (EngineVariant(modules) is not { } variant)
        {
            return null;
        }

        var parameters = FilterReading.Parameters.Select(variant.Parameter)
            .OfType<ParameterDefinition>().Where(p => p.Size > 0).ToList();
        return parameters.Count > 0 ? (variant.Sgbd, parameters) : null;
    }

    private ParameterDefinition? OdometerFor(IEnumerable<ModuleScan> modules) =>
        EngineVariant(modules)?.Parameter(model.OdometerParameter) is { Size: > 0 } parameter ? parameter : null;

    /// <summary>La variante del motor leída en este escaneo, si permite interpretar valores.</summary>
    private VariantData? EngineVariant(IEnumerable<ModuleScan> modules) =>
        modules.FirstOrDefault(m => m.Address == model.EngineAddress)
            is { Status: ResultStatus.Ok, Immature: false } engine
            ? VariantOf(engine)
            : null;
}
