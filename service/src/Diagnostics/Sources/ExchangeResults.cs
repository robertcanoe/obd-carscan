using ObdCarScan.Diagnostics.Bus;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Diagnostics.Sources;

/// <summary>De lo que pasó por el cable a lo que se le cuenta al usuario. Es igual en las dos generaciones.</summary>
internal static class ExchangeResults
{
    /// <summary>Una entrada por centralita que contesta a la búsqueda general.</summary>
    public static SourceResult<IReadOnlyList<ModuleReply>> Replies(
        IReadOnlyList<Exchange> replies, Func<byte[], Identification> decode)
    {
        if (replies is [{ Status: ExchangeStatus.NoResponse or ExchangeStatus.CableError } failure])
        {
            return Failure<IReadOnlyList<ModuleReply>>(failure);
        }

        var modules = new List<ModuleReply>();
        foreach (var module in replies.Where(r => !BmwFastFrame.IsFunctional(r.Address)).GroupBy(r => r.Address))
        {
            // Un módulo puede contestar dos veces. Si se contradice, no vale ninguna: se le preguntará a él solo.
            var answers = module.Where(r => r.IsOk).DistinctBy(r => Convert.ToHexString(r.Response!)).ToList();
            if (answers.Count <= 1)
            {
                var reply = answers.FirstOrDefault() ?? module.First();
                modules.Add(new ModuleReply(module.Key, Interpret(reply, decode)));
            }
        }

        // Una respuesta ilegible puede esconder un módulo: el resultado lo dice.
        var garbled = replies.Any(r => BmwFastFrame.IsFunctional(r.Address));
        return new SourceResult<IReadOnlyList<ModuleReply>>(ResultStatus.Ok, modules)
        {
            Problem = garbled ? "Alguna respuesta a la búsqueda llegó dañada: puede faltar un módulo poco habitual." : null,
        };
    }

    public static ExchangeOptions Options(bool once) => once ? ExchangeOptions.Unattended : ExchangeOptions.Read;

    public static SourceResult<T> Interpret<T>(Exchange exchange, Func<byte[], T> decode)
    {
        if (!exchange.IsOk)
        {
            return Failure<T>(exchange);
        }

        try
        {
            return new SourceResult<T>(ResultStatus.Ok, decode(exchange.Response!)) { Raw = exchange.Response, Exchange = exchange };
        }
        catch (DecodeException e)
        {
            return new SourceResult<T>(ResultStatus.CommError, default)
            {
                Problem = e.Message,
                Raw = exchange.Response,
                Exchange = exchange,
            };
        }
    }

    public static SourceResult<T> Failure<T>(Exchange exchange) => Describe<T>(exchange) with { Exchange = exchange };

    private static SourceResult<T> Describe<T>(Exchange exchange) => exchange.Status switch
    {
        ExchangeStatus.Rejected => new SourceResult<T>(ResultStatus.Rejected, default)
        {
            Problem = NegativeResponses.Describe(exchange.NegativeResponseCode ?? 0),
            NegativeResponseCode = exchange.NegativeResponseCode,
            Raw = exchange.Response,
        },
        ExchangeStatus.NoResponse => new SourceResult<T>(ResultStatus.NoResponse, default)
        {
            Problem = "Sin respuesta.",
        },
        ExchangeStatus.StillBusy => new SourceResult<T>(ResultStatus.CommError, default)
        {
            Problem = "La centralita pidió tiempo y no llegó a contestar.",
        },
        ExchangeStatus.CableError => new SourceResult<T>(ResultStatus.CommError, default)
        {
            Problem = "El cable no responde.",
            CableFailure = true,
        },
        _ => new SourceResult<T>(ResultStatus.CommError, default) { Problem = "Comunicación defectuosa." },
    };
}
