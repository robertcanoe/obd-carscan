using ObdCarScan.Diagnostics.Policy;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Diagnostics.Protocol;
using ObdCarScan.Diagnostics.Vehicle;

namespace ObdCarScan.Tests.Policy;

/// <summary>Qué se le puede preguntar a un coche con adaptador OBD.</summary>
public sealed class ObdPolicyTests
{
    private const byte Engine = ObdRequests.EngineAddress;

    private readonly ObdPolicy _policy = ObdPolicy.For(CarModel.Rapid);

    /// <summary>Un motor que dice tener el régimen, la velocidad y la temperatura.</summary>
    private readonly VariantData _engine = ObdTables.Instance.Variant(
        ObdTables.EngineVariant, Identification.Obd(null, []) with { Values = "0C0D05" })!;

    private bool Allowed(byte address, params byte[] request) =>
        _policy.Check(address, request, Addressing.Physical, address == Engine ? _engine : null).Allowed;

    [Fact]
    public void Ninguna_regla_se_descarta_y_todas_son_de_lectura()
    {
        Assert.Empty(_policy.Document.Discarded);
        Assert.Equal(12, _policy.Document.Rules.Count);
        Assert.All(_policy.Document.Rules, r => Assert.Equal((OperationClass.Read, false), (r.Class, r.AllowFunctional)));
    }

    [Fact]
    public void Se_permite_lo_que_lee_y_solo_a_quien_toca()
    {
        foreach (var request in new[]
        {
            ObdRequests.Supported(0x40), ObdRequests.Monitors, ObdRequests.Values([0x0C, 0x0D]), ObdRequests.FreezeFrame(0x0C),
            ObdRequests.StoredFaults, ObdRequests.PendingFaults, ObdRequests.PermanentFaults, ObdRequests.Vin, ObdRequests.Calibration,
        })
        {
            Assert.True(Allowed(Engine, request), Convert.ToHexString(request));
            // La norma OBD-II es cosa del motor: a las demás no se les pregunta así.
            Assert.False(Allowed(0x15, request), Convert.ToHexString(request));
        }

        foreach (var request in new[]
        {
            ObdRequests.PartNumber, ObdRequests.SoftwareVersion, ObdRequests.SystemName, ObdRequests.ModuleFaults,
            ObdRequests.FaultCounters(0x9A1A15),
        })
        {
            Assert.All(CarModel.Rapid.Modules, m => Assert.True(Allowed(m.Address, request)));
            // La dirección de una centralita de BMW.
            Assert.False(Allowed(0x12, request));
        }
    }

    [Fact]
    public void Lo_demas_se_deniega()
    {
        foreach (var request in new byte[][]
        {
            [0x04], [0x14, 0xFF, 0xFF, 0xFF], [0x2E, 0xF1, 0x90, 0x00], [0x2F, 0x04, 0x05, 0x03], [0x31, 0x01, 0x02, 0x03], [0x11, 0x01],
            [0x10, 0x03], [0x27, 0x01], [0x28, 0x03, 0x01], [0x85, 0x02], [0x3E, 0x00], [0x08, 0x01], [0x34, 0x00], [0x36, 0x01],
            [0x22, 0xF1, 0x90], [0x22, 0x06, 0x00], [0x19, 0x02, 0xFF], [0x19, 0x04, 0x01, 0x02, 0x03, 0xFF], [0x1A, 0x80], [0x23, 0x00],
            [0x01], [0x01, 1, 2, 3, 4, 5, 6, 7], [0x09, 0x0A], [0x02, 0x0C, 0x01], [0x03, 0x00], [],
        })
        {
            Assert.Null(ObdPolicy.Shape(request));
            Assert.All(CarModel.Rapid.Modules, m => Assert.False(Allowed(m.Address, request), Convert.ToHexString(request)));
        }
    }

    [Fact]
    public void De_valores_en_vivo_solo_se_piden_los_que_el_motor_dice_tener()
    {
        Assert.True(Allowed(Engine, 0x01, 0x0C, 0x0D, 0x05));
        Assert.False(Allowed(Engine, 0x01, 0x0C, 0x5C));
        // Sin haberlo identificado, solo se puede preguntar cuáles tiene.
        Assert.True(_policy.Check(Engine, ObdRequests.Supported(0), Addressing.Physical, null).Allowed);
        Assert.False(_policy.Check(Engine, ObdRequests.Values([0x0C]), Addressing.Physical, null).Allowed);
    }

    [Fact]
    public void A_todas_a_la_vez_no_se_pregunta_nada() =>
        Assert.False(_policy.Check(0xDF, ObdRequests.Supported(0), Addressing.Functional, _engine).Allowed);

    [Fact]
    public void En_marcha_solo_se_habla_con_el_motor_y_para_saber_que_coche_es_y_leer_valores()
    {
        Assert.True(_policy.AllowedInMotion(Engine, ObdRequests.Values([0x0D])));
        Assert.True(_policy.AllowedInMotion(Engine, ObdRequests.Vin));
        Assert.False(_policy.AllowedInMotion(Engine, ObdRequests.StoredFaults));
        Assert.False(_policy.AllowedInMotion(Engine, ObdRequests.Calibration));
        Assert.All(CarModel.Rapid.Modules.Where(m => m.Address != Engine), m =>
        {
            Assert.False(_policy.AllowedInMotion(m.Address, ObdRequests.Values([0x0D])));
            Assert.False(_policy.AllowedInMotion(m.Address, ObdRequests.ModuleFaults));
        });
    }

    /// <summary>Aunque alguien cambiase el fichero de reglas, lo que no es una lectura conocida no entra.</summary>
    [Theory]
    [InlineData("04", 0)]
    [InlineData("14 FF FF FF", 2)]
    [InlineData("2E F1 90 ??", 0)]
    [InlineData("22 F1 90", 0)]
    [InlineData("19 02 FF", 0)]
    [InlineData("?? 01", 0)]
    [InlineData("03", 2)]
    public void Una_regla_que_se_sale_de_las_lecturas_se_descarta(string request, int operationClass)
    {
        var document = PolicyDocument.Parse(
            $$"""{"version":1,"rules":[{"id":"x","title":"x","class":{{operationClass}},"request":"{{request}}","addresses":["01"]}]}""",
            ObdPolicy.Shape);

        Assert.Empty(document.Rules);
        Assert.Single(document.Discarded);
    }

    /// <summary>La de los BMW no ha ganado nada con esto, ni esta admite lo suyo.</summary>
    [Fact]
    public void Las_dos_politicas_no_se_mezclan()
    {
        var bmw = OperationPolicy.Default();
        Assert.False(bmw.Check(0x12, ObdRequests.StoredFaults, Addressing.Physical, null).Allowed);
        Assert.False(bmw.Check(0x12, ObdRequests.Supported(0), Addressing.Physical, null).Allowed);
        Assert.False(bmw.Check(0x12, ObdRequests.ModuleFaults, Addressing.Physical, null).Allowed);
        Assert.False(Allowed(Engine, KwpRequests.Identification));
        Assert.False(Allowed(Engine, KwpRequests.ClearFaults));
    }
}
