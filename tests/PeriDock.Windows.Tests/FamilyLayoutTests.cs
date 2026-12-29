using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    [Fact]
    public void SharedMailboxNeedsTwoCompleteNumberedVendorArrays()
    {
        var field = new NativeDevices.ValueCaps { Page = 0xff02, Report = 8, Bits = 8, Count = 16 };
        var extra = field with { Report = 7, Count = 4 };
        var pair = new HidReportIds(8, 8);
        Assert.True(NativeDevices.SharedFields([field, extra], 17, [field], 17, pair));
        Assert.True(NativeDevices.SharedFields([field], 17, [field, extra], 17, pair));
        Assert.False(NativeDevices.SharedFields([field], 17, [field], 17, pair));
        Assert.False(NativeDevices.SharedFields([field, extra], 17, [extra], 17, pair));
        Assert.False(NativeDevices.SharedFields([field, extra], 17, [field, field], 17, pair));
        foreach (var bad in new[] { field with { Bits = 4, Count = 32 }, field with { Count = 15 },
            field with { Page = 1 }, field with { IsRange = 1 }, field with { Report = 7 },
            field with { Report = 0 }, field with { IsAlias = 1 }, field with { Flags = 1 } })
        {
            Assert.False(NativeDevices.SharedFields([field, extra], 17, [bad], 17, pair));
            Assert.False(NativeDevices.SharedFields([bad, extra], 17, [field], 17, pair));
        }
        Assert.False(NativeDevices.SharedFields([field, extra with { Page = 1 }], 17, [field], 17, pair));
        Assert.False(NativeDevices.SharedFields([field, extra with { Report = 0 }], 17, [field], 17, pair));
    }

    [Theory]
    [InlineData(HidProtocol.CompXPower, 17, 8, 8)]
    [InlineData(HidProtocol.BitMouse, 64, 8, 8)]
    [InlineData(HidProtocol.EvisionKeys, 64, 4, 4)]
    [InlineData(HidProtocol.NearMouse, 256, 0xa0, 0xa1)]
    public async Task OtherReportsAndClassNamesDoNotHideAProvenFamily(
        HidProtocol protocol, int output, byte send, byte read)
    {
        var p = SharedBattery.Profiles.First(x => x.Protocol == protocol && x.Link != LinkKind.Cable && x.Pid != 0x111a);
        var node = Node(p, "status", p.Channel);
        var status = node with { Info = node.Info with { OutputLength = output, FeatureLength = 9,
            DedicatedReport = null, SharedReports = new(send, read) } };
        var source = Node(p, "input", InputFunction(p.Kind)) with
            { Product = p.Kind == DeviceKind.Keyboard ? "HID Keyboard Device" : "HID-compliant mouse" };
        var d = HidInventory.Assemble([source, status]);
        Assert.True(d.AutoReadCandidate);
        Assert.True(HidInventory.Assemble([status, source with { Product = "USB 输入设备" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, source with { Product = "Different receiver" }]).AutoReadCandidate);
        Assert.Equal(output, HidCatalog.Request(HidCatalog.Match(d)!, StatusQuery.Battery).Payload.Length);
        foreach (var bad in new[] { status.Info with { SharedReports = new(1, 1) },
            status.Info with { SharedReports = null }, status.Info with { OutputLength = output + 1 },
            status.Info with { DirectionalReports = new(send, read) }, status.Info with { DedicatedReport = read },
            status.Info with { FeatureLength = 2048 } })
            Assert.False(HidInventory.Assemble([source, status with { Info = bad }]).AutoReadCandidate);

        var clock = new CatalogClock();
        var replay = new Replay();
        await using var monitor = new DeviceMonitor(new SingleEndpoint(d), [new HidBatteryAdapter(replay, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync(true);
        Assert.Empty(replay.Queries);
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.Advance(TimeSpan.FromSeconds(1));
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance(TimeSpan.FromHours(1));
        await monitor.RefreshAsync(true);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
    }

    [Fact]
    public void BusFallbackPinsASecondMatchingProductAndRechecksTheLiveContainer()
    {
        var p = SharedBattery.Profiles.First(x => x.Protocol == HidProtocol.CompXPower && x.Link == LinkKind.Receiver);
        const string name = "X2 Wireless 8K Receiver";
        var raw = Node(p, "status", p.Channel);
        var status = raw with { Product = name, UsesBusName = true, Info = StatusMetadata(p, raw.Info) };
        var primary = Node(p, "primary", InputFunction(p.Kind)) with { Product = name };
        var device = HidInventory.Assemble([primary, status]);
        Assert.True(device.AutoReadCandidate);
        var port = HidCatalog.Match(device)!.Collection;
        Assert.NotNull(port.StatusBusKey);
        Assert.True(WindowsHid.ProductMatches(port, name, null, false, (name, primary.ContainerHint)));
        Assert.False(WindowsHid.ProductMatches(port, name, name, false));
        Assert.False(WindowsHid.ProductMatches(port, name, null, false, (name, new string('D', 32))));
        Assert.False(WindowsHid.ProductMatches(port, name, null, false, ("DFU", primary.ContainerHint)));
        Assert.False(HidInventory.Assemble([primary with { UsesBusName = true }, status]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([primary with { Product = "USB Input Device" }, status]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([primary, status with { Product = "X1 Wireless 8K Receiver" }]).AutoReadCandidate);
    }
}
