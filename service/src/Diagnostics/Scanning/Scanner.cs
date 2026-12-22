using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Diagnostics.Scanning;

/// <summary>
/// Lee el coche módulo a módulo. Es un iterador: entrega el progreso después de cada petición para que
/// el trabajador pueda atender antes algo más prioritario o cancelar.
/// </summary>
public sealed class Scanner(IDiagnosisSource source, ProfileStore? profile, TimeProvider? time = null)
{
    private const string OdometerParameter = "ISKME";
    private const string NotRead = "No se llegaron a leer sus averías.";

    /// <summary>DDE, DSC, KOMBI e IHKA guardan los intervalos de servicio (F-41).</summary>
    public static readonly IReadOnlyList<byte> IntervalModules = [0x12, 0x29, 0x60, 0x78];

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<ModuleScan> _modules = [];
    private DateTimeOffset _started;
    private string? _problem;
    private string? _vin;
    private int? _odometer;
    private FilterReading? _filter;
    private IReadOnlyList<byte>? _scope;

    public ScanResult? Result { get; private set; }

    /// <param name="knownAddresses">Módulos vistos antes en este coche: si no contestan, se dice.</param>
    /// <param name="only">Para reintentar módulos concretos, sin buscar los demás.</param>
    public IEnumerable<ScanProgress> Run(IReadOnlyCollection<byte> knownAddresses, IReadOnlyCollection<byte>? only = null)
    {
        _started = _time.GetUtcNow();
        var replies = new Dictionary<byte, ModuleReply>();
        List<byte> addresses;
        if (only is null)
        {
            var discovery = source.Discover();
            yield return new ScanProgress(0, 0, null, "Buscando centralitas");
            if (!discovery.IsOk)
            {
                Finish(complete: false, discovery.Problem);
                yield break;
            }

            _problem = discovery.Problem;
            replies = discovery.Value!.ToDictionary(r => r.Address);
            addresses = replies.Keys
                .Union(E90Modules.All.Where(m => m.Core).Select(m => m.Address))
                .Union(knownAddresses)
                .Order()
                .ToList();
        }
        else
        {
            _scope = addresses = [.. only.Distinct().Order()];
            yield return new ScanProgress(0, addresses.Count, null, "Reintentando");
        }

        for (var index = 0; index < addresses.Count; index++)
        {
            var address = addresses[index];
            var name = E90Modules.Find(address).ShortName;
            ScanProgress Progress(string step) => new(index + 1, addresses.Count, address, $"{name}: {step}");

            var identification = replies.TryGetValue(address, out var reply)
                ? reply.Identification
                : source.Identify(address);
            if (!replies.ContainsKey(address))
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
                continue;
            }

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
                var variant = module.Sgbd is null ? null : profile?.Variant(module.Sgbd);
                var scanned = module.Faults!.ToList();
                for (var i = 0; i < faults.Value!.Count; i++)
                {
                    var fault = faults.Value[i];
                    scanned[i] = ReadDetail(address, fault, variant, out var cable);
                    _modules[slot] = module = module with { Faults = [.. scanned] };
                    if (cable)
                    {
                        Finish(complete: false, scanned[i].DetailProblem);
                        yield break;
                    }

                    yield return Progress($"detalle {fault.Code:X4}");
                }
            }

            var info = source.ReadInfoMemory(address);
            _modules[slot] = module with { InfoStatus = info.Status, Info = info.IsOk ? info.Value : null };
            if (info.CableFailure)
            {
                Finish(complete: false, info.Problem);
                yield break;
            }

            yield return Progress("memoria de información");

            if (IntervalModules.Contains(address))
            {
                var intervals = source.ReadServiceIntervals(address);
                _modules[slot] = _modules[slot] with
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

        if (_modules.Any(m => m.Address == KwpRequests.CasAddress && m.Status == ResultStatus.Ok))
        {
            var vin = source.ReadVin();
            _vin = vin.IsOk ? vin.Value : null;
            yield return new ScanProgress(addresses.Count, addresses.Count, KwpRequests.CasAddress, "Bastidor");
        }

        if (OdometerFor(_modules) is { } odometer)
        {
            var values = source.ReadEngineValues([odometer], define: true);
            _odometer = values.IsOk ? (int)Math.Round(values.Value![0].Value) : null;
            yield return new ScanProgress(addresses.Count, addresses.Count, KwpRequests.EngineAddress, "Kilometraje");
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
            yield return new ScanProgress(addresses.Count, addresses.Count, KwpRequests.EngineAddress, "Filtro de partículas");
        }

        Finish(complete: true, _problem);
    }

    /// <summary>Guarda lo leído hasta el momento (también si se cancela a medias).</summary>
    public ScanResult Finish(bool complete, string? problem)
    {
        Result = new ScanResult
        {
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

    private ModuleScan Identify(byte address, SourceResult<Identification> identification)
    {
        var module = new ModuleScan(address)
        {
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

        if (identification.Value is not { } id || profile is null)
        {
            return module;
        }

        var match = VariantResolver.Resolve(profile.Routing, address, id.VariantIndex, id.Family);
        var variant = match.Sgbd is null ? null : profile.Variant(match.Sgbd);
        return module with { Sgbd = variant?.Sgbd, Immature = variant?.IsImmature ?? false };
    }

    private ScannedFault ReadDetail(byte address, FaultEntry fault, VariantData? variant, out bool cableFailure)
    {
        // Sin variante fiable el detalle se pide igual, pero solo se guarda en bruto.
        var reliable = variant is { IsImmature: false } ? variant : null;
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
        var engine = modules.FirstOrDefault(m => m.Address == KwpRequests.EngineAddress);
        if (engine is not { Status: ResultStatus.Ok, Sgbd: { } sgbd, Immature: false }
            || profile?.Variant(sgbd) is not { } variant)
        {
            return null;
        }

        var parameters = FilterReading.Parameters.Select(variant.Parameter)
            .OfType<ParameterDefinition>().Where(p => p.Size > 0).ToList();
        return parameters.Count > 0 ? (sgbd, parameters) : null;
    }

    private ParameterDefinition? OdometerFor(IEnumerable<ModuleScan> modules)
    {
        var engine = modules.FirstOrDefault(m => m.Address == KwpRequests.EngineAddress);
        if (engine is not { Status: ResultStatus.Ok, Sgbd: { } sgbd, Immature: false })
        {
            return null;
        }

        return profile?.Variant(sgbd)?.Parameter(OdometerParameter) is { Size: > 0 } parameter ? parameter : null;
    }
}
