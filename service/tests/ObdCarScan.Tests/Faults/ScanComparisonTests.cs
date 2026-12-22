using ObdCarScan.Diagnostics.Faults;
using ObdCarScan.Diagnostics.Scanning;
using ObdCarScan.Diagnostics.Sources;

namespace ObdCarScan.Tests.Faults;

/// <summary>T-206: nuevas, desaparecidas y persistentes; y «no comparable» si falta un módulo.</summary>
public sealed class ScanComparisonTests
{
    [Fact]
    public void Separa_nuevas_desaparecidas_y_persistentes()
    {
        var before = Scan(null, Module(0x12, (0x4CE0, 0xE1), (0x4A5E, 0x20)));
        var after = Scan(null, Module(0x12, (0x4CE0, 0x21), (0x4521, 0x60)));

        var module = Assert.Single(ScanComparison.Compare(before, after));

        Assert.True(module.Comparable);
        Assert.Equal([new ComparedFault(0x4521, null, 0x60)], module.New);
        Assert.Equal([new ComparedFault(0x4A5E, 0x20, null)], module.Gone);
        Assert.Equal([new ComparedFault(0x4CE0, 0xE1, 0x21)], module.Persistent);
    }

    [Fact]
    public void Un_modulo_que_no_se_leyo_en_uno_de_los_dos_no_es_comparable()
    {
        var before = Scan(null,
            Module(0x12, (0x4CE0, 0xE1)),
            Module(0x40, (0xD904, 0x20)),
            Module(0x72, (0x9CB2, 0x20)));
        var after = Scan(null,
            new ModuleScan(0x12) { Status = ResultStatus.NoResponse },
            new ModuleScan(0x40) { FaultsStatus = ResultStatus.Rejected, Faults = null });

        var comparison = ScanComparison.Compare(before, after).ToDictionary(m => m.Address);

        Assert.All(comparison.Values, m =>
        {
            Assert.False(m.Comparable);
            Assert.Empty(m.Gone);
        });
        Assert.Equal("No contestó en el escaneo posterior.", comparison[0x12].Reason);
        Assert.Equal("No se pudieron leer sus averías en el escaneo posterior.", comparison[0x40].Reason);
        Assert.Equal("No se leyó en el escaneo posterior.", comparison[0x72].Reason);
    }

    [Fact]
    public void Un_reintento_parcial_solo_compara_sus_modulos()
    {
        var before = Scan(null, Module(0x12, (0x4CE0, 0xE1)), Module(0x72, (0x9CB2, 0x20)));
        var after = Scan([0x72], Module(0x72));

        var module = Assert.Single(ScanComparison.Compare(before, after));

        Assert.Equal(0x72, module.Address);
        Assert.Equal([new ComparedFault(0x9CB2, 0x20, null)], module.Gone);
    }

    private static ScanResult Scan(byte[]? scope, params ModuleScan[] modules) =>
        new() { StartedAt = DateTimeOffset.UnixEpoch, Modules = modules, Scope = scope };

    private static ModuleScan Module(byte address, params (ushort Code, byte Status)[] faults) =>
        new(address) { Faults = faults.Select(f => new ScannedFault(f.Code, f.Status)).ToList() };
}
