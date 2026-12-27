using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Policy;

/// <summary>Registro de todo lo que sale (o se intenta que salga) por el cable.</summary>
public interface IExchangeLog
{
    void Exchanged(Exchange exchange, Addressing addressing);

    void Denied(byte address, ReadOnlyMemory<byte> request, string reason);
}

/// <summary>Una petición que la política no autoriza. Nunca llega al cable.</summary>
public class PolicyViolationException(string message) : Exception(message);

/// <summary>Una petición que se ha parado porque no consta que el coche esté parado.</summary>
public sealed class MotionInterlockException(string message) : PolicyViolationException(message);

/// <summary>Sabe si el coche está parado.</summary>
public interface IMotionInterlock
{
    /// <returns>Null si consta que está parado; si no, por qué no se le puede preguntar.</returns>
    string? MotionProblem { get; }
}

/// <summary>
/// El único camino hacia el cable para el resto de la aplicación: comprueba la política y el movimiento, envía y
/// registra. Las escrituras exigen una <see cref="OperationGrant"/> y que el <see cref="WriteLock"/> esté abierto, y en el
/// programa nunca lo está.
/// </summary>
/// <remarks>
/// En marcha, o sin saber si el coche está parado, solo se habla con la electrónica del motor, y solo para saber cuál
/// es y leer valores. A las demás centralitas (airbag, frenos, dirección…) no les llega nada, venga de donde venga.
/// </remarks>
public sealed class GuardedBus(
    IEcuBus bus, OperationPolicy policy, Func<byte, VariantData?> variantAt, IExchangeLog log,
    IMotionInterlock interlock, WriteLock writes, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public bool IsOpen => bus.IsOpen;

    /// <param name="options">Cómo enviarla; por defecto, como una lectura pedida por el usuario.</param>
    public Exchange Read(byte address, ReadOnlySpan<byte> request, ExchangeOptions? options = null)
    {
        var decision = policy.Check(address, request, Addressing.Physical, variantAt(address));
        if (!decision.Allowed || decision.Rule!.Class != OperationClass.Read)
        {
            throw Deny(address, request, decision.Allowed ? "Las escrituras no van por aquí." : decision.Reason);
        }

        if (!AllowedInMotion(address, request))
        {
            CheckMotion(address, request);
        }

        var exchange = bus.Send(address, request, options ?? ExchangeOptions.Read);
        log.Exchanged(exchange, Addressing.Physical);
        return exchange;
    }

    public IReadOnlyList<Exchange> Broadcast(ReadOnlySpan<byte> request)
    {
        var everyone = BmwFastFrame.FunctionalFor(request);
        var decision = policy.Check(everyone, request, Addressing.Functional, null);
        if (!decision.Allowed || decision.Rule!.Class != OperationClass.Read)
        {
            throw Deny(everyone, request, decision.Reason);
        }

        CheckMotion(everyone, request);
        var replies = bus.SendFunctional(request, ExchangeOptions.Functional);
        foreach (var reply in replies)
        {
            log.Exchanged(reply, Addressing.Functional);
        }

        return replies;
    }

    /// <summary>Envía una escritura autorizada una sola vez, sin reintentos. Con el cierre echado no envía nada.</summary>
    /// <exception cref="WriteBlockedException">La aplicación es de solo lectura.</exception>
    public Exchange Write(OperationGrant grant)
    {
        var request = grant.Request.ToArray();
        if (!writes.IsOpen)
        {
            log.Denied(grant.Address, request, WriteLock.Reason);
            throw new WriteBlockedException(WriteLock.Reason);
        }

        var decision = policy.Check(grant.Address, request, Addressing.Physical, variantAt(grant.Address));
        if (!decision.Allowed)
        {
            throw Deny(grant.Address, request, decision.Reason);
        }

        CheckMotion(grant.Address, request);
        if (!grant.TryConsume(_time.GetUtcNow()))
        {
            throw Deny(grant.Address, request, "La autorización ha caducado o ya se usó.");
        }

        var exchange = bus.Send(grant.Address, request, ExchangeOptions.Write);
        log.Exchanged(exchange, Addressing.Physical);
        return exchange;
    }

    /// <summary>Identificar la DDE y leer sus valores en vivo: lo que hace falta para saber si el coche se mueve.</summary>
    private static bool AllowedInMotion(byte address, ReadOnlySpan<byte> request) =>
        address == KwpRequests.EngineAddress
        && (Answers.IsIdentification(request) || request is [0x2C, 0x10, ..]
            || (request is [0x22, var high, _] && UdsRequests.IsMeasurement(high)));

    private void CheckMotion(byte address, ReadOnlySpan<byte> request)
    {
        if (interlock.MotionProblem is { } reason)
        {
            log.Denied(address, request.ToArray(), reason);
            throw new MotionInterlockException(reason);
        }
    }

    private PolicyViolationException Deny(byte address, ReadOnlySpan<byte> request, string reason)
    {
        log.Denied(address, request.ToArray(), reason);
        return new PolicyViolationException(reason);
    }
}
