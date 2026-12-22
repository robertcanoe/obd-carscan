using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Tests.Faults;

/// <summary>T-205: la regla de gravedad en todas las combinaciones de estado, testigo y frecuencia.</summary>
public sealed class SeverityRuleTests
{
    [Theory]
    // Presencia (bits 5-6), testigo (bit 7), frecuencia → gravedad.
    [InlineData(0x60, false, null, SeverityLevel.Medium)]
    [InlineData(0x60, false, 4, SeverityLevel.Medium)]
    [InlineData(0x60, false, 5, SeverityLevel.Medium)]
    [InlineData(0x60, true, null, SeverityLevel.High)]
    [InlineData(0x60, true, 4, SeverityLevel.High)]
    [InlineData(0x60, true, 5, SeverityLevel.High)]
    [InlineData(0x40, false, null, SeverityLevel.Low)]
    [InlineData(0x40, false, 4, SeverityLevel.Low)]
    [InlineData(0x40, false, 5, SeverityLevel.Medium)]
    [InlineData(0x40, true, null, SeverityLevel.Medium)]
    [InlineData(0x40, true, 4, SeverityLevel.Medium)]
    [InlineData(0x40, true, 5, SeverityLevel.Medium)]
    [InlineData(0x20, false, null, SeverityLevel.Low)]
    [InlineData(0x20, false, 4, SeverityLevel.Low)]
    [InlineData(0x20, false, 5, SeverityLevel.Medium)]
    [InlineData(0x20, true, null, SeverityLevel.Medium)]
    [InlineData(0x20, true, 4, SeverityLevel.Medium)]
    [InlineData(0x20, true, 5, SeverityLevel.Medium)]
    [InlineData(0x00, false, null, SeverityLevel.Info)]
    [InlineData(0x00, false, 4, SeverityLevel.Info)]
    [InlineData(0x00, false, 200, SeverityLevel.Info)]
    [InlineData(0x00, true, null, SeverityLevel.Medium)]
    [InlineData(0x00, true, 4, SeverityLevel.Medium)]
    [InlineData(0x00, true, 200, SeverityLevel.Medium)]
    public void Cada_combinacion_tiene_su_gravedad(int presence, bool lamp, int? frequency, SeverityLevel expected)
    {
        foreach (var testNotCompleted in new[] { 0x00, 0x10 })
        {
            var raw = (byte)(presence | (lamp ? 0x80 : 0) | testNotCompleted);
            var severity = SeverityRule.Evaluate(new FaultStatus(raw), frequency);
            Assert.Equal(expected, severity.Level);
            Assert.NotEmpty(severity.Reason);
        }
    }

    [Fact]
    public void La_regla_se_puede_mostrar_entera() =>
        Assert.Equal(
            [SeverityLevel.High, SeverityLevel.Medium, SeverityLevel.Low, SeverityLevel.Info],
            SeverityRule.Explanation.Select(l => l.Level));
}
