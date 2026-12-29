using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Descriptor and product-string fixtures only. No device handles or input reports.
public sealed class RazerLayoutTests
{
    private static Endpoint Fixture(ushort pid) =>
        CatalogTests.ApprovedFixture(RazerStatus.Profiles().Single(p => p.Pid == pid));

    private static HidInterface Auxiliary(ushort pid) =>
        new("macro", 0x1532, pid, 1, 1, 1, 2, 9, 0, 0) { PointerReport = 10, CollectionNumber = 2 };

    [Theory]
    [InlineData(0x009a, "ProClickM")]
    [InlineData(0x009f, "Razer Viper Mini Signature Edition")]
    [InlineData(0x00c7, "Razer Pro Click V2 Vertical Edition")]
    [InlineData(0x00c8, "Razer Pro Click V2 Vertical Edition")]
    [InlineData(0x00d6, "Razer Basilisk V3 Pro 35K")]
    [InlineData(0x00d7, "Razer Basilisk V3 Pro 35K")]
    public void AlternateProductNamesAreExactAndPidSpecific(int pid, string product)
    {
        var raw = Fixture((ushort)pid);
        Assert.True(HidCatalog.Classify(raw with { Name = product }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Name = product + " II" }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(Fixture(0x00c1) with { Name = product }).AutoReadCandidate);
    }

    [Fact]
    public void AuxiliaryPointersAreExcludedOnlyForExactKnownReports()
    {
        ushort[] products = [0x007d, 0x0090, 0x009a, 0x009c, 0x009f, 0x00a6, 0x00a8, 0x00ab, 0x00b0,
            0x00b4, 0x00b7, 0x00b8, 0x00b9, 0x00bf, 0x00c1, 0x00c3, 0x00c5, 0x00c8, 0x00cd,
            0x00d1, 0x00d4, 0x00d7, 0x00db, 0x00df];
        foreach (ushort pid in products)
        {
            var raw = Fixture(pid);
            var first = raw.Interfaces![0] with { PointerReport = 0 };
            var macro = Auxiliary(pid);
            var main = HidCatalog.Classify(raw with { Interfaces = [macro, first] });
            Assert.True(main.AutoReadCandidate);
            Assert.Equal(AutomaticReadTrigger.Activity, main.AutomaticTrigger);
            Assert.Equal(first, HidCatalog.Match(main)!.Collection);
            foreach (var extra in new[] { macro with { PointerReport = null }, macro with { PointerReport = 9 },
                         macro with { CollectionNumber = 3 }, macro with { InputLength = 8 },
                         macro with { FeatureLength = 91 }, macro with { InputSourceAlias = first.HandleKey },
                         macro with { Interface = 0 }, macro with { HandleKey = first.HandleKey } })
                Assert.False(HidCatalog.Classify(raw with { Interfaces = [first, extra] }).AutoReadCandidate);
            Assert.False(HidCatalog.Classify(raw with { Interfaces = [first, macro, macro] }).AutoReadCandidate);
            Assert.False(HidCatalog.Classify(raw with { Interfaces = [first with { UnnumberedFeature = false }, macro] })
                .AutoReadCandidate);
        }
        var unknown = Fixture(0x00c0);
        Assert.False(HidCatalog.Classify(unknown with
            { Interfaces = [unknown.Interfaces![0], Auxiliary(0x00c0)] }).AutoReadCandidate);
    }

    [Theory]
    [InlineData(0x00e5)]
    [InlineData(0x00e6)]
    public void ViperV4UsesOnlyItsFeatureMailboxAlongsideTheMediaAndVendorPorts(int product)
    {
        ushort pid = (ushort)product;
        var raw = Fixture(pid);
        var feature = raw.Interfaces![0];
        var pointer = raw.Interfaces![1];
        var extra = new HidInterface("vendor", 0x1532, pid, 1, 4, 0xff13, 1, 62, 62, 62);
        var media = new HidInterface("media", 0x1532, pid, 1, 1, 0x0c, 1, 16, 0, 0) { CollectionNumber = 3 };
        var legacy = new HidInterface("legacy", 0x1532, pid, 1, 0, 0x0c, 1, 3, 0, 0);
        var list = new List<HidInterface> { media, extra, pointer, legacy, feature };
        if (pid == 0x00e6) list.Add(Auxiliary(pid));
        var selected = HidCatalog.Classify(raw with { Interfaces = list });
        Assert.True(selected.AutoReadCandidate);
        Assert.Equal(feature, HidCatalog.Match(selected)!.Collection);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. list, legacy] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. list, feature] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. list.Where(p => p != extra)] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [.. list.Where(p => p != pointer)] }).AutoReadCandidate);
    }

    [Fact]
    public void MissingProofSlotsOrMultipleOwnersDoNotGrantAutomaticUse()
    {
        var raw = Fixture(0x00c1);
        var primary = raw.Interfaces![0];
        var other = primary with { HandleKey = "other", Interface = 2, Usage = 6 };
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [primary, other] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [primary, other with { FeatureLength = 0, Usage = 5 }] })
            .AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Key = raw.Key with { Slot = 2 } }).AutoReadCandidate);
        foreach (var changed in new[] { primary with { PointerReport = 3 }, primary with { InputLength = 0 },
                     primary with { InputLength = 14 }, primary with { InputLength = 8 },
                     primary with { DedicatedReport = 1 }, primary with { DirectionalReports = new(4, 5) },
                     primary with { UnnumberedFeature = false }, primary with { HandleKey = "" } })
            Assert.False(HidCatalog.Classify(raw with { Interfaces = [changed] }).AutoReadCandidate);
        var viper = Fixture(0x007a);
        Assert.True(HidCatalog.Classify(viper with { Interfaces = [viper.Interfaces![0] with { InputLength = 14 }] })
            .AutoReadCandidate);
    }
}
