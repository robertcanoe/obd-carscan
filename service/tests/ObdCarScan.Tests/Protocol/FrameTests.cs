using ObdCarScan.Diagnostics.Protocol;

namespace ObdCarScan.Tests.Protocol;

public sealed class FrameTests
{
    [Fact]
    public void BuildsTheRequestsOfAnnexE()
    {
        Assert.Equal(Convert.FromHexString("8212F11A80"), BmwFastFrame.Physical(0x12, [0x1A, 0x80]));
        Assert.Equal(Convert.FromHexString("C2EFF11A80"), BmwFastFrame.Functional([0x1A, 0x80]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(255)]
    public void ResponseFramesRoundTrip(int length)
    {
        var data = Enumerable.Range(0, length).Select(i => (byte)i).ToArray();

        Assert.True(BmwFastFrame.TryParse(BmwFastFrame.Response(0x12, data), out var target, out var source, out var parsed));
        Assert.Equal(0xF1, target);
        Assert.Equal(0x12, source);
        Assert.Equal(data, parsed);
    }

    [Fact]
    public void RejectsBadChecksumAndShortFrames()
    {
        var frame = BmwFastFrame.Response(0x12, [0x58, 0x00]);
        frame[^1]++;

        Assert.False(BmwFastFrame.TryParse(frame, out _, out _, out _));
        Assert.False(BmwFastFrame.TryParse(BmwFastFrame.Response(0x12, [0x58, 0x00])[..^1], out _, out _, out _));
    }
}
