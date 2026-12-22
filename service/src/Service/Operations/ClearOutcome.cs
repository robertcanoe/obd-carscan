using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;

namespace ObdCarScan.Service.Operations;

/// <summary>
/// En qué ha quedado un borrado. Lo decide lo que se relee, no lo que dijo la centralita: puede contestar que sí y no
/// borrar, que no y haber borrado, o no llegar a contestar.
/// </summary>
public static class ClearOutcome
{
    /// <summary>Hasta aquí la respuesta al detalle repite el código y el estado; después va lo que guarda.</summary>
    private const int StoredFrom = 5;

    /// <summary>Qué ha sido de una avería, comparando lo que guardaba antes con lo que guarda ahora.</summary>
    /// <param name="after">Null si ya no está en la lista.</param>
    public static FaultOutcome Compare(ScannedFault before, ScannedFault? after)
    {
        if (after is null)
        {
            return FaultOutcome.Cleared;
        }

        if (before.RawDetail is not { Length: > StoredFrom } old || after.RawDetail is not { Length: > StoredFrom } now)
        {
            return FaultOutcome.Present;
        }

        if (old.AsSpan(StoredFrom).SequenceEqual(now.AsSpan(StoredFrom)))
        {
            return FaultOutcome.Unchanged;
        }

        // Al borrarla se pierde lo guardado: si ha vuelto, cuenta otra vez desde el principio.
        var restarted = after.Detail?.Frequency < before.Detail?.Frequency
            || after.Detail?.Records.Count < before.Detail?.Records.Count
            || after.Detail?.Records.FirstOrDefault()?.MileageKm > before.Detail?.Records.FirstOrDefault()?.MileageKm;
        return restarted ? FaultOutcome.Returned : FaultOutcome.Present;
    }

    /// <param name="write">Lo que contestó la centralita, o null si no se llegó a saber.</param>
    /// <param name="reread">Si después se pudieron leer sus averías.</param>
    public static (OperationOutcome Outcome, string Message) Describe(
        SourceResult<bool>? write, bool reread, IReadOnlyList<OperationFaultResult> faults)
    {
        int Total(FaultOutcome result) => faults.Count(f => f.Result == result);
        var gone = Total(FaultOutcome.Cleared);
        var returned = Total(FaultOutcome.Returned);
        var unchanged = Total(FaultOutcome.Unchanged);
        var unclear = Total(FaultOutcome.Present);
        var erased = gone + returned;
        var added = Total(FaultOutcome.New) is > 0 and var found
            ? $" Además, hay {Count(found, "nueva", "nuevas")}."
            : "";
        const string unread = " No se han podido releer las averías: escanea el módulo para ver cómo quedó.";
        var state = reread ? $" Al releer: {List(gone, returned, unchanged, unclear)}.{added}" : unread;

        if (write is { IsOk: true })
        {
            if (!reread)
            {
                return (OperationOutcome.Unknown, "La centralita contestó que sí, pero no se ha podido comprobar." + unread);
            }

            if (unchanged + unclear > 0)
            {
                return (OperationOutcome.Incomplete, (erased == 0 && unclear == 0
                    ? "La centralita contestó que sí, pero no ha borrado nada."
                    : "La centralita contestó que sí, pero no consta que lo haya borrado todo.") + state);
            }

            return (OperationOutcome.Verified, returned == 0
                ? "Borrado y comprobado: al releer no queda ninguna de las anteriores. Si su causa sigue, pueden volver al " +
                  $"arrancar o circular.{added}"
                : $"Borrado y comprobado: {Count(gone, "borrada", "borradas")} y {Count(returned, "ha vuelto", "han vuelto")}, " +
                  $"señal de que su causa sigue presente.{added}");
        }

        if (write is { Status: ResultStatus.Rejected })
        {
            return erased > 0
                ? (OperationOutcome.Unknown, $"La centralita dijo que no ({write.Problem}), pero algo ha cambiado.{state}")
                : (OperationOutcome.Rejected, $"La centralita ha rechazado el borrado ({write.Problem}).{state}");
        }

        return (OperationOutcome.Unknown,
            $"No se sabe si la centralita borró ({write?.Problem ?? "no hubo respuesta"}) y no se ha vuelto a enviar.{state}");
    }

    private static string List(int gone, int returned, int unchanged, int unclear)
    {
        var parts = new List<string>();
        void Add(int number, string one, string many)
        {
            if (number > 0)
            {
                parts.Add(Count(number, one, many));
            }
        }

        Add(gone, "ya no está", "ya no están");
        Add(returned, "se borró y ha vuelto", "se borraron y han vuelto");
        Add(unchanged, "sigue igual que antes", "siguen igual que antes");
        Add(unclear, "sigue, sin saber si ha vuelto o no se borró", "siguen, sin saber si han vuelto o no se borraron");
        return parts.Count switch
        {
            0 => "no hay nada que comparar",
            1 => parts[0],
            _ => $"{string.Join(", ", parts[..^1])} y {parts[^1]}",
        };
    }

    private static string Count(int number, string one, string many) => $"{number} {(number == 1 ? one : many)}";
}
