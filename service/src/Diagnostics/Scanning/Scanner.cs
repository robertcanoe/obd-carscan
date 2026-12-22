using ObdCarScan.Diagnostics.Modules;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Sources;

namespace ObdCarScan.Diagnostics.Scanning;

/// <summary>
/// Lee el coche módulo a módulo. Es un iterador: entrega el progreso después de cada petición para que
/// el trabajador pueda atender antes algo más prioritario o cancelar.
/// </summary>
public sealed class Scanner(IDiagnosisSource source, ProfileStore? profile, TimeProvider? time = null)
{
    private const string OdometerParameter = "ISKME";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly List<ModuleScan> _modules = [];
    private DateTimeOffset _started;
    private string? _problem;
    private string? _vin;
    private int? _odometer;

    public ScanResult? Result { get; private set; }

    /// <param name="knownAddresses">Módulos vistos antes en este coche: si no contestan, se dice.</param>
    public IEnumerable<ScanProgress> Run(IReadOnlyCollection<byte> knownAddresses)
    {
        _started = _time.GetUtcNow();
        var discovery = source.Discover();
        yield return new ScanProgress(0, 0, null, "Buscando centralitas");
        if (!discovery.IsOk)
        {
            Finish(complete: false, discovery.Problem);
            yield break;
        }

        _problem = discovery.Problem;
        var replies = discovery.Value!.ToDictionary(r => r.Address);
        var addresses = replies.Keys
            .Union(E90Modules.All.Where(m => m.Core).Select(m => m.Address))
            .Union(knownAddresses)
            .Order()
            .ToList();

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

            var module = Identify(address, identification);
            if (identification.Status == ResultStatus.NoResponse)
            {
                _modules.Add(module);
                continue;
            }

            var faults = source.ReadFaults(address);
            yield return Progress("averías");
            if (faults.CableFailure)
            {
                _modules.Add(module with { FaultsStatus = faults.Status, FaultsProblem = faults.Problem });
                Finish(complete: false, faults.Problem);
                yield break;
            }

            module = module with { FaultsStatus = faults.Status, FaultsProblem = faults.Problem };
            if (faults.IsOk)
            {
                var variant = module.Sgbd is null ? null : profile?.Variant(module.Sgbd);
                var scanned = new List<ScannedFault>();
                foreach (var fault in faults.Value!)
                {
                    var detail = ReadDetail(address, fault, variant, out var cable);
                    scanned.Add(detail);
                    yield return Progress($"detalle {fault.Code:X4}");
                    if (cable)
                    {
                        _modules.Add(module with { Faults = scanned });
                        Finish(complete: false, detail.DetailProblem);
                        yield break;
                    }
                }

                module = module with { Faults = scanned };
            }

            var info = source.ReadInfoMemory(address);
            yield return Progress("memoria de información");
            module = module with { InfoStatus = info.Status, Info = info.IsOk ? info.Value : null };
            _modules.Add(module);
            if (info.CableFailure)
            {
                Finish(complete: false, info.Problem);
                yield break;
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
            Vin = _vin,
            OdometerKm = _odometer,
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
