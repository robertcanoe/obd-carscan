using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Profile;

public sealed class VariantResolverTests
{
    private static VariantMatch Resolve(byte address, ushort index, string? family) =>
        VariantResolver.Resolve(DemoProfile.Store.Routing, address, index, family);

    [Fact]
    public void ResolvesByAddressIndexAndFamily()
    {
        Assert.Equal("d71n47c0", Resolve(0x12, 0x0040, "WB").Sgbd);
        Assert.Equal("otra_familia", Resolve(0x12, 0x0040, "XX").Sgbd);
        Assert.Equal("d71n47a0", Resolve(0x12, 0x0011, "WB").Sgbd);
    }

    [Fact]
    public void NeverChoosesBetweenTwoCandidates()
    {
        var match = Resolve(0x12, 0x0040, null);

        Assert.Null(match.Sgbd);
        Assert.Equal(2, match.Candidates.Count);
    }

    [Fact]
    public void UnknownModuleHasNoCandidates()
    {
        Assert.Empty(Resolve(0x12, 0x7777, "WB").Candidates);
        Assert.Empty(Resolve(0x12, 0x0040, "ZZ").Candidates);
    }
}
