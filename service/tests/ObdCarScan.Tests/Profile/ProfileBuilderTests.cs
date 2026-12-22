using Microsoft.Data.Sqlite;
using ObdCarScan.Diagnostics.Profile;
using ObdCarScan.Tests.Support;

namespace ObdCarScan.Tests.Profile;

public sealed class ProfileBuilderTests
{
    [Fact]
    public void KeepsOnlyE8xE9xVariantsAndTheE89Family()
    {
        var store = DemoProfile.Store;

        Assert.NotNull(store.Variant("frm_87"));
        Assert.Null(store.Variant("moto"));
        Assert.DoesNotContain(store.Routing, r => r.Sgbd == "moto");
    }

    [Fact]
    public void MarksRevisionZeroAsImmature()
    {
        Assert.True(DemoProfile.Variant("d71n47a0").IsImmature);
        Assert.False(DemoProfile.Variant("d71n47c0").IsImmature);
    }

    [Fact]
    public void CopiesTextsWithoutTheRepeatedCode()
    {
        var dde = DemoProfile.Variant("d71n47c0");

        Assert.Equal("Prueba: bujía de precalentamiento del cilindro 2", dde.FaultTexts[0x4A5E]);
        Assert.Equal("Prueba: entrada informativa", DemoProfile.Variant("cas").InfoTexts[0x9400]);
        Assert.Equal("P0299", DemoProfile.Store.Pcode(0x0299)!.Code);
        Assert.Null(DemoProfile.Store.Pcode(0x1234));
    }

    [Fact]
    public void ReadsEnvironmentListsFromBothTables()
    {
        var dde = DemoProfile.Variant("d71n47c0");

        Assert.Equal([5, 6, 7], dde.EnvironmentByCode[0x4CE0].Select(i => (int)i));
        Assert.Equal([5, 6], dde.EnvironmentByCode[0x4A5E].Select(i => (int)i));
        Assert.Empty(dde.EnvironmentByCode[0x480A]);
        Assert.Equal([5, 0xFFFF], dde.EnvironmentByCode[0x4521].Select(i => (int)i));
        Assert.Equal([1, 3], DemoProfile.Variant("frm_87").DefaultEnvironment!.Select(i => (int)i));
    }

    [Fact]
    public void KnowsWhichServicesEachVariantDocuments()
    {
        var dde = DemoProfile.Variant("d71n47c0");
        Assert.True(dde.Documents(DocumentedServices.FaultDetail | DocumentedServices.InfoMemory
            | DocumentedServices.ServiceIntervals | DocumentedServices.ClearAllFaults));

        // La DSC no describe memoria de información; el FRM y la ayuda al aparcamiento no describen «borrar todas».
        Assert.False(DemoProfile.Variant("dsc_87").Documents(DocumentedServices.InfoMemory));
        Assert.False(DemoProfile.Variant("frm_87").Documents(DocumentedServices.ClearAllFaults));
        Assert.Equal(DocumentedServices.FaultDetail, DemoProfile.Variant("pdc_87").Services);
    }

    [Fact]
    public void CopiesTheSpecificCauseOfEachFault()
    {
        var dde = DemoProfile.Variant("d71n47c0");

        Assert.Equal(0x1006, dde.FaultTypes[(0x4165, 1)]);
        Assert.Equal("Prueba: filtro obstruido", dde.TypeTexts[0x1006]);
        // La base de origen escribe algunos signos como entidades HTML.
        Assert.Equal("Prueba: presión > consigna", dde.TypeTexts[0x1004]);
        Assert.DoesNotContain(dde.FaultTypes, t => t.Value == 0);
        Assert.Equal("00021111", dde.ExtendedGroups);
        Assert.Equal(4, dde.ExtendedTypes.Count);
        // «ja» dice que el byte llega, pero no cómo se reparte: no se interpreta.
        Assert.True(DemoProfile.Variant("jbbf87").Layout!.Extended);
        Assert.Null(DemoProfile.Variant("jbbf87").ExtendedGroups);
    }

    [Fact]
    public void Knows_who_made_each_unit_and_leaves_out_the_unknown_maker()
    {
        var suppliers = DemoProfile.Store.Variant("d71n47c0")!.Suppliers;

        Assert.Equal("Fábrica de prueba", suppliers[0x08]);
        Assert.Equal("Antigua → Nueva", suppliers[0x01]);
        Assert.DoesNotContain((byte)0xFF, suppliers.Keys);
        Assert.Empty(DemoProfile.Store.Variant("dsc_87")!.Suppliers);
    }

    [Fact]
    public void FingerprintChangesWithTheTables()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-test-").FullName;
        var source = Path.Combine(directory, "origen.sqlite");
        var target = Path.Combine(directory, "perfil.sqlite");
        var modified = DemoProfile.Source();
        modified.Table("moto", "MESSWERTETAB", ["ARG", "ID"], ["X", "0x0001"]);
        modified.Variant("nueva").Route("nueva", 0x12, 0x0041, "WB").Table("nueva", "FORTTEXTE", ["ORT"], ["0x0001"]);
        modified.Write(source);

        var result = ProfileBuilder.Build(source, target, "abc");
        var store = ProfileStore.TryOpen(target, out _)!;

        Assert.Equal("abc", store.SourceSha256);
        Assert.True(result.Faults >= 7);
        Assert.Equal(1, result.ImmatureVariants);
        Assert.Equal(DemoProfile.Variant("d71n47c0").Fingerprint, store.Variant("d71n47c0")!.Fingerprint);
        Assert.NotEqual(DemoProfile.Variant("d71n47c0").Fingerprint, store.Variant("nueva")!.Fingerprint);
    }

    [Fact]
    public void FingerprintChangesWithTheDocumentedServices()
    {
        var directory = Directory.CreateTempSubdirectory("obd-carscan-test-").FullName;
        var target = Path.Combine(directory, "perfil.sqlite");
        var source = Path.Combine(directory, "origen.sqlite");
        var modified = DemoProfile.Source();
        modified.Services("pdc_87", clear: true);
        modified.Write(source);
        ProfileBuilder.Build(source, target, "abc");
        var store = ProfileStore.TryOpen(target, out _)!;

        Assert.NotEqual(DemoProfile.Variant("pdc_87").Fingerprint, store.Variant("pdc_87")!.Fingerprint);
        Assert.Equal(DemoProfile.Variant("rad2").Fingerprint, store.Variant("rad2")!.Fingerprint);
    }

    [Fact]
    public void ExplainsWhyAProfileCannotBeUsed()
    {
        Assert.Null(ProfileStore.TryOpen("/no/existe.sqlite", out var missing));
        Assert.Contains("no se ha generado", missing);

        var old = Path.Combine(Directory.CreateTempSubdirectory("obd-carscan-test-").FullName, "viejo.sqlite");
        using (var connection = new SqliteConnection($"Data Source={old};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE meta(key TEXT, value TEXT); INSERT INTO meta VALUES ('schema_version','0')";
            command.ExecuteNonQuery();
        }

        Assert.Null(ProfileStore.TryOpen(old, out var outdated));
        Assert.Contains("formato anterior", outdated);
    }
}
