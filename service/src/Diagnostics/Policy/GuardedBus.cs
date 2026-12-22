using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Profile;

namespace ObdCarScan.Diagnostics.Policy;

/// <summary>Registro de todo lo que sale (o se intenta que salga) por el cable.</summary>
public interface IExchangeLog
{
    void Exchanged(Exchange exchange, Addressing addressing);

    void Denied(byte address, ReadOnlyMemory<byte> request, string reason);
}

/// <summary>Una petición que la política no autoriza. Nunca llega al cable.</summary>
public sealed class PolicyViolationException(string message) : Exception(message);

/// <summary>
/// El único camino hacia el cable para el resto de la aplicación: comprueba la política, envía y
/// registra. Las escrituras exigen una <see cref="OperationGrant"/>.
/// </summary>
public sealed class GuardedBus(
    IEcuBus bus, OperationPolicy policy, Func<byte, VariantData?> variantAt, IExchangeLog log,
    TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public bool IsOpen => bus.IsOpen;

    public Exchange Read(byte address, ReadOnlySpan<byte> request)
    {
        var decision = policy.Check(address, request, Addressing.Physical, variantAt(address));
        if (!decision.Allowed || decision.Rule!.Class != OperationClass.Read)
        {
            throw Deny(address, request, decision.Allowed ? "Las escrituras no van por aquí." : decision.Reason);
        }

        var exchange = bus.Send(address, request, ExchangeOptions.Read);
        log.Exchanged(exchange, Addressing.Physical);
        return exchange;
    }

    public IReadOnlyList<Exchange> Broadcast(ReadOnlySpan<byte> request)
    {
        var decision = policy.Check(0xEF, request, Addressing.Functional, null);
        if (!decision.Allowed || decision.Rule!.Class != OperationClass.Read)
        {
            throw Deny(0xEF, request, decision.Reason);
        }

        var replies = bus.SendFunctional(request, ExchangeOptions.Functional);
        foreach (var reply in replies)
        {
            log.Exchanged(reply, Addressing.Functional);
        }

        return replies;
    }

    /// <summary>Envía una escritura autorizada una sola vez, sin reintentos.</summary>
    public Exchange Write(OperationGrant grant)
    {
        var request = grant.Request.ToArray();
        var decision = policy.Check(grant.Address, request, Addressing.Physical, variantAt(grant.Address));
        if (!decision.Allowed)
        {
            throw Deny(grant.Address, request, decision.Reason);
        }

        if (!grant.TryConsume(_time.GetUtcNow()))
        {
            throw Deny(grant.Address, request, "La autorización ha caducado o ya se usó.");
        }

        var exchange = bus.Send(grant.Address, request, ExchangeOptions.Write);
        log.Exchanged(exchange, Addressing.Physical);
        return exchange;
    }

    private PolicyViolationException Deny(byte address, ReadOnlySpan<byte> request, string reason)
    {
        log.Denied(address, request.ToArray(), reason);
        return new PolicyViolationException(reason);
    }
}
