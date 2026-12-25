using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class PanelOrderTests
{
    private readonly Clock clock = new();
    private static Endpoint Device(string name) => new(new(name, LinkKind.Receiver), name, DeviceKind.Mouse, LinkState.Online);

    private DeviceMonitor Monitor(Preferences settings, params Endpoint[] endpoints) => new(
        new Inventory(endpoints), [new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(66))))],
        settings, clock);

    private static IEnumerable<string> InGroup(DeviceMonitor monitor, PanelGroup group) =>
        monitor.Snapshot().Where(x => x.PanelGroup == group).OrderBy(x => x.PanelRank ?? int.MaxValue).Select(x => x.Id);

    [Fact]
    public async Task ReorderPersistsWithIndependentRanksAndLeavesTaskbarSettingsIntact()
    {
        var a = Device("A");
        var b = Device("B");
        var c = Device("C");
        var options = new Preferences { Pinned = a.Id };
        options.Devices[a.Id] = new(Order: 2, ShowOnTaskbar: true, TaskbarColor: 0x112233);
        options.Devices[b.Id] = new(Order: 3, ShowOnTaskbar: true);
        var directory = Directory.CreateTempSubdirectory("PeriDock-test-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            await using var monitor = Monitor(options, a, b, c);
            await monitor.RefreshAsync();
            var old = monitor.Settings;
            int saves = 0, notifications = 0;
            monitor.SaveRequested += snapshot => { saves++; store.Save(snapshot); };
            monitor.Changed += () => notifications++;
            Assert.True(monitor.TrySetPanelOrder(PanelGroup.Connected, [c.Id, b.Id, a.Id]));
            Assert.Equal(1, saves);
            Assert.Equal(1, notifications);
            Assert.Empty(old.PanelPositions);
            Assert.Equal(options.For(a.Id), monitor.Settings.For(a.Id));
            Assert.Equal(a.Id, monitor.Settings.Pinned);
            Assert.Equal([a.Id, b.Id], TaskbarDevices.Select(monitor.Snapshot(), false).Select(d => d.Id));

            await using var restored = Monitor(store.Load().Value, a, b, c);
            await restored.RefreshAsync();
            Assert.Equal(ListOrder.Custom, restored.Capture().Order);
            Assert.Equal([c.Id, b.Id, a.Id], InGroup(restored, PanelGroup.Connected));
            restored.Configure(b.Id, restored.Settings.For(b.Id) with { Hidden = true });
            Assert.True(restored.TrySetPanelOrder(PanelGroup.Connected, [a.Id, c.Id]));
            restored.Configure(a.Id, restored.Settings.For(a.Id) with { Hidden = true });
            Assert.True(restored.TrySetPanelOrder(PanelGroup.Hidden, [b.Id, a.Id]));
            Assert.Equal([b.Id, a.Id], InGroup(restored, PanelGroup.Hidden));
            restored.Configure(a.Id, options.For(a.Id));
            restored.Configure(b.Id, options.For(b.Id));
            Assert.Equal([a.Id, b.Id, c.Id], InGroup(restored, PanelGroup.Connected));
            restored.SetOrder(ListOrder.Battery);
            restored.SetOrder(ListOrder.Custom);
            Assert.Equal([a.Id, b.Id, c.Id], InGroup(restored, PanelGroup.Connected));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task IncompleteDuplicateForeignOrStaleOrdersDoNotWriteAnything()
    {
        var a = Device("A");
        var b = Device("B");
        var c = Device("C");
        await using var monitor = Monitor(new(), a, b, c);
        await monitor.RefreshAsync();
        monitor.Configure(c.Id, new(Hidden: true));
        int saves = 0;
        monitor.SaveRequested += _ => saves++;
        Assert.False(monitor.TrySetPanelOrder(PanelGroup.Connected, [b.Id, a.Id, c.Id]));
        Assert.False(monitor.TrySetPanelOrder(PanelGroup.Connected, [a.Id, a.Id]));
        Assert.False(monitor.TrySetPanelOrder(PanelGroup.Connected, [a.Id, c.Id]));
        Assert.False(monitor.TrySetPanelOrder(PanelGroup.Hidden, [c.Id]));
        Assert.False(monitor.TrySetPanelOrder(PanelGroup.Disconnected, [b.Id, a.Id]));
        Assert.Equal(0, saves);
        Assert.Equal(ListOrder.Battery, monitor.Settings.Sort);
        Assert.Empty(monitor.Settings.PanelPositions);
    }

    [Fact]
    public void LegacyUsbFilteringAndUnsupportedReportsArePresentationOnly()
    {
        var unknown = new Endpoint(new("USB", LinkKind.Usb), "USB", DeviceKind.Other, LinkState.Unknown);
        var view = new ChannelView(unknown, LinkState.Unknown, Failure.None, [], [], false);
        var card = Assert.Single(DeviceLayout.Cards([view], new()));
        Assert.Equal(PanelGroup.Hidden, card.PanelGroup);
        Assert.False(card.Options.Hidden);
        var named = card with { Options = new(Alias: "USB") };
        Assert.Equal(PanelGroup.Disconnected, named.PanelGroup);
        var unsupported = named with { Active = view with { Error = Failure.Unsupported } };
        Assert.Equal(PanelGroup.Hidden, unsupported.PanelGroup);
        Assert.Equal(Failure.Unsupported, unsupported.Active.Error);
        Assert.False(unsupported.Options.Hidden);
    }
}
