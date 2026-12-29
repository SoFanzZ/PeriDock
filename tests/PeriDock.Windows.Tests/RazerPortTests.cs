using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class RazerPortTests
{
    [Theory]
    [InlineData(0x00c1)]
    [InlineData(0x00e5)]
    [InlineData(0x00e6)]
    public void CompositeMouseIsIdentifiedRegardlessOfCollectionOrder(int product)
    {
        ushort pid = (ushort)product;
        bool v4 = pid is 0x00e5 or 0x00e6;
        string name = v4 ? "Razer Viper V4 Pro" : "Razer Viper V3 Pro";
        var ports = new List<HidInventory.Collection>();
        void Add(string key, int mi, ushort page, ushort usage, int input, int output, int feature,
            byte? report = null, bool unnamed = false)
        {
            var port = new HidInterface(key, 0x1532, pid, 1, mi, page, usage, input, output, feature)
                { UnnumberedFeature = feature == 91, PointerReport = report };
            ports.Add(new(new string('A', 32), unnamed ? "" : name, key, port, new string('B', 32),
                null, null, unnamed));
        }

        Add("media", 1, 12, 1, 16, 0, 0);
        Add("macro", 1, 1, 6, 16, pid == 0x00e5 ? 0 : 2, 0);
        Add("boot", 2, 1, 6, 9, 2, 0);
        Add("legacy", 0, 12, 1, 3, 0, 0, unnamed: true);
        Add("system", 0, 1, 128, 2, 0, 0, unnamed: true);
        Add("main", 0, 1, 2, 9, 0, v4 ? 0 : 91, 0);
        if (pid != 0x00e5) Add("aux", 1, 1, 2, 9, 0, 0, 10);
        if (v4)
        {
            Add("feature", 3, 12, 1, 0, 0, 91);
            Add("vendor", 4, 0xff13, 1, 62, 62, 62);
        }
        foreach (var sequence in new[] { ports.ToArray(), ports.AsEnumerable().Reverse().ToArray() })
        {
            var device = HidInventory.Assemble(sequence);
            Assert.True(device.AutoReadCandidate);
            Assert.Equal(v4 ? "feature" : "main", HidCatalog.Match(device)!.Collection.HandleKey);
            Assert.Equal(pid == 0x00e5 ? LinkKind.Cable : LinkKind.Receiver, device.Link);
        }
        Add("extra", 4, 1, 2, 9, 0, 0);
        Assert.False(HidInventory.Assemble(ports).AutoReadCandidate);
    }

    [Fact]
    public void AutomaticFeatureHandleAdmitsOneLevelRequestForItsOwnProductOnly()
    {
        var level = new RazerStatus.Request(0x00c1, false);
        var charge = new RazerStatus.Request(0x00c1, true);
        int used = 0;
        Assert.False(WindowsHid.AdmitRazerRequest(0x00c0, true, level, ref used));
        Assert.False(WindowsHid.AdmitRazerRequest(0x00c1, true, charge, ref used));
        Assert.Equal(0, used);
        Assert.True(WindowsHid.AdmitRazerRequest(0x00c1, true, level, ref used));
        Assert.False(WindowsHid.AdmitRazerRequest(0x00c1, true, level, ref used));
        Assert.False(WindowsHid.AdmitRazerRequest(0x00c1, true, charge, ref used));
        Assert.True(WindowsHid.AdmitRazerRequest(0x00c1, false, charge, ref used));
    }

    [Fact]
    public void FeatureCheckExcludesKeyboardInputWrongManufacturerAndWrongReportSize()
    {
        var mouse = new HidInterface("fake", 0x1532, 0x00c1, 1, 0, 1, 2, 9, 0, 91);
        var consumer = new HidInterface("fake", 0x1532, 0x00e6, 1, 3, 12, 1, 0, 0, 91);
        Assert.True(WindowsHid.IsRazerMailbox(mouse));
        Assert.True(WindowsHid.IsRazerMailbox(consumer));
        foreach (var port in new[] { mouse, consumer })
        {
            Assert.False(WindowsHid.IsRazerMailbox(port with { Usage = 6 }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { Interface = 1 }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { Vid = 0xdead }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { FeatureLength = 62 }));
            Assert.False(WindowsHid.IsRazerMailbox(port with { OutputLength = 91 }));
        }
    }
}
