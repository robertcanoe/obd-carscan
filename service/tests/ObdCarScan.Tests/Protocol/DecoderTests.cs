using ObdCarScan.CableSimulator;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Protocol;

/// <summary>T-111: las siete respuestas del anexo E.</summary>
public sealed class DecoderTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));

    [Fact]
    public void Identification()
    {
        var data = SimulatedCar.Identification(7_810_123, 0x0040, "WB", new DateOnly(2009, 3, 12), 0x05);

        var identification = Diagnostics.Protocol.Identification.Decode(data);

        Assert.Equal("7810123", identification.PartNumber);
        Assert.Equal(0x0040, identification.VariantIndex);
        Assert.Equal("WB", identification.Family);
        Assert.Equal(new DateOnly(2009, 3, 12), identification.ProductionDate);
        Assert.Equal((byte)0x05, identification.Supplier);
        Assert.Equal(["01.02.03", "04.05.06", "07.08.09"], identification.SoftwareVersions);
    }

    [Fact]
    public void ShortIdentificationIsAnError() =>
        Assert.Throws<DecodeException>(() => Diagnostics.Protocol.Identification.Decode([0x5A, 0x80]));

    [Fact]
    public void FaultListAndStatusBits()
    {
        var faults = FaultList.DecodeFaults(Hex("58 03 A6 D1 62 4A 5E A0 4C E0 40"));

        Assert.Equal([0xA6D1, 0x4A5E, 0x4CE0], faults.Select(f => (int)f.Code));
        Assert.Equal(FaultPresence.Active, faults[0].Status.Presence);
        Assert.False(faults[0].Status.WarningLamp);
        Assert.Equal(FaultPresence.Stored, faults[1].Status.Presence);
        Assert.True(faults[1].Status.WarningLamp);
        Assert.Equal(FaultPresence.Pending, faults[2].Status.Presence);
        Assert.Empty(FaultList.DecodeFaults(Hex("58 00")));
    }

    [Theory]
    [InlineData("58 02 A6 D1 62")]
    [InlineData("58 01 A6 D1 62 00")]
    [InlineData("7F 18 22")]
    [InlineData("58")]
    public void WrongFaultListIsAnErrorNotAPartialList(string response) =>
        Assert.Throws<DecodeException>(() => FaultList.DecodeFaults(Hex(response)));

    [Fact]
    public void InformationMemory()
    {
        var entry = Assert.Single(FaultList.DecodeInfoMemory(Hex("62 20 00 01 94 00 20")));

        Assert.Equal(0x9400, entry.Code);
    }

    [Fact]
    public void AnnexDetailOfTheLightModule()
    {
        var detail = FaultDetail.Decode(Hex("57 01 A8 AB 24 04 50 77 C4 91"), DemoProfile.Variant("frm_70"))!;

        Assert.Equal(0xA8AB, detail.Code);
        Assert.Equal(4, detail.Frequency);
        var record = Assert.Single(detail.Records);
        Assert.Equal(164_792, record.MileageKm);
        Assert.Equal(13.84, record.Values[0].Value!.Value, 2);
        Assert.Equal(290, record.Values[1].Value);
    }

    [Fact]
    public void AnnexDetailOfTheJunctionBox()
    {
        var detail = FaultDetail.Decode(Hex("57 01 A6 D1 61 00 FF 28 5A 23 01 80 01 F3"), DemoProfile.Variant("jbbf70"))!;

        Assert.Equal(255, detail.Frequency);
        Assert.Equal(40, detail.Counter);
        // El byte que sigue al estado es el tipo ampliado; el síntoma va en el propio estado (61: bit 0).
        Assert.Equal((byte)0x00, detail.Extended);
        Assert.Equal((byte)0x01, detail.Status.Symptom);
        var record = Assert.Single(detail.Records);
        Assert.Equal(184_600, record.MileageKm);
        Assert.Equal(38.4, record.Values[0].Value!.Value, 2);
        Assert.Equal(13.84, record.Values[1].Value!.Value, 2);
    }

    [Fact]
    public void AnnexDetailWithOnlyMileages()
    {
        var detail = FaultDetail.Decode(Hex("57 01 A1 25 21 04 45 7B 58 B9"), DemoProfile.Variant("cas"))!;

        Assert.Equal(4, detail.Frequency);
        Assert.Equal([142_296, 181_704], detail.Records.Select(r => r.MileageKm));
    }

    [Theory]
    [InlineData("57 01 A8 AB 24 04 50 77 C4")]
    [InlineData("57 01 A8 AB 24 04 50 77 C4 91 00")]
    [InlineData("57 01 A8 AB 24")]
    public void DetailWithAWrongLengthIsAnError(string response) =>
        Assert.Throws<DecodeException>(() => FaultDetail.Decode(Hex(response), DemoProfile.Variant("frm_70")));

    [Fact]
    public void NoDetailIsNotAnError() =>
        Assert.Null(FaultDetail.Decode(Hex("57 00"), DemoProfile.Variant("frm_70")));

    [Fact]
    public void UnknownEnvironmentReferenceRejectsTheWholeDetail() =>
        Assert.Throws<DecodeException>(() =>
            FaultDetail.Decode(Hex("57 01 45 21 E1 00 00 00 03 28 59 D8 0E 74 76"), DemoProfile.Variant("d71n47c0")));

    [Fact]
    public void EnumeratedValuesUseTheirTextTable()
    {
        var detail = FaultDetail.Decode(
            Hex("57 01 A6 D1 20 00 01 28 5A 23 C4 04"), DemoProfile.Variant("jbbf87"))!;

        var terminal = detail.Records[0].Values[1];
        Assert.Equal("conectado", terminal.Text);
        Assert.Equal(1, terminal.Value);
    }

    [Fact]
    public void AnnexServiceIntervals()
    {
        var intervals = ServiceInterval.Decode(Hex(
            "62 10 01 02 18 A2 01 02 2B 91 00 00 00 00 00 06 0D 5F 01 02 25 5D 00 00 00 00 00"));

        Assert.Equal(2, intervals.Count);
        Assert.Equal((0x02, 63_060, IntervalUnit.Distance, 43),
            ((int)intervals[0].Kind, intervals[0].Remaining, intervals[0].Unit, intervals[0].PercentAvailable));
        Assert.Equal((0x06, 34_230, 37),
            ((int)intervals[1].Kind, intervals[1].Remaining, intervals[1].PercentAvailable));
    }

    [Fact]
    public void TruncatedServiceIntervalsAreAnError() =>
        Assert.Throws<DecodeException>(() => ServiceInterval.Decode(Hex("62 10 01 02 18 A2 01")));

    [Fact]
    public void VinAndItsMask()
    {
        var vin = Vin.Decode([0x62, 0x10, 0x10, .. System.Text.Encoding.ASCII.GetBytes(SimulatedCar.DemoVin)]);

        Assert.Equal(SimulatedCar.DemoVin, vin);
        Assert.Equal("VIN••••••••••0001", Vin.Mask(vin));
    }

    [Fact]
    public void AnnexBatteryVoltage()
    {
        var battery = DemoProfile.Variant("d71n47c0").Parameter("IUBAT2")!;

        var value = Assert.Single(LiveData.Decode([0x6C, 0x10, 0x91, 0x10], [battery]));

        Assert.Equal(37_136, value.Raw);
        Assert.Equal(14_449.8, value.Value, 1);
    }

    [Fact]
    public void LiveDataWithTheWrongLengthIsAnError()
    {
        var battery = DemoProfile.Variant("d71n47c0").Parameter("IUBAT2")!;

        Assert.Throws<DecodeException>(() => LiveData.Decode([0x6C, 0x10, 0x91], [battery]));
    }
}
