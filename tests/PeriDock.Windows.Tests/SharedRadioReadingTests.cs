using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    [Theory]
    [InlineData(0x373b, 0x1014, HidProtocol.CompXPower)]
    [InlineData(0x373b, 0x1f92, HidProtocol.BitMouse)]
    [InlineData(0x32c2, 0x038c, HidProtocol.Raigor)]
    [InlineData(0x1a2c, 0x8f14, HidProtocol.SemicoKeys)]
    [InlineData(0x3057, 0x1ff0, HidProtocol.VaxeePower)]
    public async Task UnlistedRadioFromInventoryToDesktopStaysQuietUntilItsOwnInput(
        ushort vid, ushort pid, HidProtocol protocol)
    {
        var example = SharedBattery.Profiles.First(p => p.Protocol == protocol && p.Link == LinkKind.Receiver);
        string product = protocol == HidProtocol.VaxeePower ? "VAXEE 2.4 GHz Wireless Mouse" :
            example.Kind == DeviceKind.Keyboard ? "Wireless Keyboard Receiver" : "Gaming Mouse 8K Dongle";
        var template = Node(example, "status", example.Channel);
        var status = template with
        {
            Product = product,
            Info = StatusMetadata(example, template.Info) with { Vid = vid, Pid = pid, Interface = example.Channel.Interface ?? 1 }
        };
        var source = status with { Info = Port(example, "input", InputFunction(example.Kind)) with { Vid = vid, Pid = pid } };
        var d = HidInventory.Assemble([source, status]);
        Assert.True(d.AutoReadCandidate);
        Assert.Equal(protocol.ToString(), d.BatteryProtocol);
        Assert.False(HidInventory.Assemble([status, source with { Product = "Other receiver" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, source with { Product = "Wireless Mouse Upgrade" }]).AutoReadCandidate);
        Assert.False(HidInventory.Assemble([status, source, source with
            { Info = source.Info with { HandleKey = "input2" } }]).AutoReadCandidate);
        var replay = new Replay();
        var clock = new CatalogClock();
        await using var monitor = new DeviceMonitor(new SingleEndpoint(d), [new HidBatteryAdapter(replay, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync(true);
        Assert.Empty(replay.Queries);
        var input = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.False(monitor.RequestReceiverWake(input with { InterfaceKey = "other" }));
        Assert.True(monitor.RequestReceiverWake(input));
        clock.Advance(TimeSpan.FromSeconds(1));
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(protocol == HidProtocol.VaxeePower ? 75 : 73, Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance(TimeSpan.FromHours(1));
        await monitor.RefreshAsync(true);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
    }

    [Fact]
    public void MissingReportIdDoesNotOfferAnIneffectiveManualTrial()
    {
        foreach (var p in SharedBattery.Profiles.Where(p => p.Reports.HasValue))
        {
            var status = Node(p, "status", p.Channel) with { Product = p.Products[0] };
            var input = Node(p, "input", InputFunction(p.Kind)) with { Product = p.Products[0] };
            var partial = HidInventory.Assemble([input, status]);
            Assert.False(partial.AutoReadCandidate);
            Assert.False(partial.PreviewProtocol);
            Assert.Equal(UsbMatch.LayoutMismatch, partial.UsbMatch);
            Assert.Null(HidCatalog.Match(partial));
            if (p.Link == LinkKind.Cable)
            {
                var supported = HidInventory.Assemble([input with { BatteryPercent = 51 }, status]);
                Assert.Equal(51, supported.SystemPercent);
                Assert.False(supported.PreviewProtocol);
            }
        }
    }

    [Fact]
    public void KnownDriverConflictsBlockTheAutomaticExchange()
    {
        foreach (var id in SharedBattery.Protocols)
        {
            Assert.True(WindowsHid.AutomaticMailboxFree(id, _ => false));
            foreach (string name in new[] { "batteryhub-taskbar", "ATKHUB", "ATK HUB", "VGN HUB", "VXE HUB", "DriverCore" })
                Assert.False(WindowsHid.AutomaticMailboxFree(id, n => n == name));
        }
    }
}
