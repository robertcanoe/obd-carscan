using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;
using ObdCarScan.Service.Operations;

namespace ObdCarScan.Tests.Operations;

/// <summary>En qué quedó un borrado, caso a caso.</summary>
public sealed class ClearOutcomeTests
{
    private static ScannedFault Fault(int frequency, int km, byte status = 0x24, byte value = 0x10) =>
        new(0x4CE0, status)
        {
            RawDetail = [0x57, 0x01, 0x4C, 0xE0, status, (byte)frequency, (byte)(km / 8 >> 8), (byte)(km / 8), value],
            Detail = new FaultDetail(0x4CE0, new FaultStatus(status), null, null, frequency, null, [new FaultRecord(km, [])]),
        };

    [Fact]
    public void Se_sabe_si_una_averia_ha_vuelto_o_no_se_ha_borrado()
    {
        var before = Fault(frequency: 3, km: 180_000);

        Assert.Equal(FaultOutcome.Cleared, ClearOutcome.Compare(before, null));
        Assert.Equal(FaultOutcome.Unchanged, ClearOutcome.Compare(before, Fault(3, 180_000)));
        // Solo ha cambiado el estado: lo que guarda es lo mismo, así que no se borró.
        Assert.Equal(FaultOutcome.Unchanged, ClearOutcome.Compare(before, Fault(3, 180_000, status: 0x61)));
        Assert.Equal(FaultOutcome.Returned, ClearOutcome.Compare(before, Fault(1, 187_648)));
        Assert.Equal(FaultOutcome.Returned, ClearOutcome.Compare(Fault(1, 180_000), Fault(1, 187_648)));
        // Otros datos, sin nada que diga que ha empezado de nuevo: no se elige.
        Assert.Equal(FaultOutcome.Present, ClearOutcome.Compare(before, Fault(3, 180_000, value: 0x99)));
        Assert.Equal(FaultOutcome.Present, ClearOutcome.Compare(before, new ScannedFault(0x4CE0, 0x24)));
        Assert.Equal(FaultOutcome.Present, ClearOutcome.Compare(new ScannedFault(0x4CE0, 0x24), Fault(1, 187_648)));
    }

    private static readonly SourceResult<bool> Accepted = new(ResultStatus.Ok, true);
    private static readonly SourceResult<bool> Refused = new(ResultStatus.Rejected, false) { Problem = "condiciones" };
    private static readonly SourceResult<bool> Lost = new(ResultStatus.NoResponse, false) { Problem = "sin respuesta" };

    [Theory]
    [InlineData("sí", true, "Cleared Cleared", OperationOutcome.Verified, "no queda ninguna")]
    [InlineData("sí", true, "Cleared Returned", OperationOutcome.Verified, "1 borrada y 1 ha vuelto")]
    [InlineData("sí", true, "Cleared New", OperationOutcome.Verified, "1 nueva")]
    [InlineData("sí", true, "Unchanged Unchanged", OperationOutcome.Incomplete, "no ha borrado nada")]
    [InlineData("sí", true, "Cleared Unchanged", OperationOutcome.Incomplete, "1 ya no está y 1 sigue igual que antes")]
    [InlineData("sí", true, "Cleared Present", OperationOutcome.Incomplete, "sin saber si ha vuelto")]
    [InlineData("sí", false, "Unread Unread", OperationOutcome.Unknown, "no se ha podido comprobar")]
    [InlineData("no", true, "Unchanged Unchanged", OperationOutcome.Rejected, "ha rechazado")]
    [InlineData("no", false, "Unread", OperationOutcome.Rejected, "No se han podido releer")]
    [InlineData("no", true, "Cleared Unchanged", OperationOutcome.Unknown, "algo ha cambiado")]
    [InlineData("nada", true, "Cleared Cleared", OperationOutcome.Unknown, "2 ya no están")]
    [InlineData("nada", true, "Unchanged", OperationOutcome.Unknown, "no se ha vuelto a enviar")]
    [InlineData("corte", false, "Unread", OperationOutcome.Unknown, "no hubo respuesta")]
    public void El_resultado_lo_decide_lo_que_se_relee(
        string answer, bool reread, string results, OperationOutcome expected, string text)
    {
        var write = answer switch { "sí" => Accepted, "no" => Refused, "nada" => Lost, _ => null };
        var faults = results.Split(' ').Select((r, i) =>
            new OperationFaultResult(i, i.ToString("X4"), "Prueba", false, Enum.Parse<FaultOutcome>(r))).ToList();

        var (outcome, message) = ClearOutcome.Describe(write, reread, faults);

        Assert.Equal(expected, outcome);
        Assert.Contains(text, message, StringComparison.Ordinal);
    }
}
