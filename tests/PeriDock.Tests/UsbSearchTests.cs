using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class UsbSearchTests
{
    private static Endpoint Device(string bus, LinkKind kind, int? slot = null) =>
        new(new(bus, kind, slot), "同名设备", DeviceKind.Keyboard, LinkState.Online);

    [Theory]
    [InlineData(LinkKind.Usb)]
    [InlineData(LinkKind.Cable)]
    [InlineData(LinkKind.NearLink)]
    [InlineData(LinkKind.Receiver)]
    public async Task ANewOrReinsertedBusIsMatchedEvenWithoutABatteryReport(LinkKind kind)
    {
        var first = Device("prior", kind);
        var second = Device("new", kind);
        var source = new Inventory(first);
        await using var monitor = new DeviceMonitor(source, [], new(), new Clock());
        Assert.False(monitor.BeginUsbSearch());
        await monitor.RefreshAsync();
        Assert.True(monitor.BeginUsbSearch());
        Assert.Empty(monitor.Capture().UsbMatches!);
        source.Items = [first, second];
        await monitor.RefreshAsync();
        var state = monitor.ReviewReminders(new Notifications());
        Assert.Equal(second.Id, Assert.Single(state.UsbMatches!));
        Assert.All(state.Cards, card => Assert.Null(card.Percent));
        source.Remove(new(second.BusId));
        Assert.Empty(monitor.Capture().UsbMatches!);
        source.Items = [first];
        source.Remove(new(first.BusId));
        // No UI update is required between removal and reconnect.
        await monitor.RefreshAsync();
        Assert.Equal(first.Id, Assert.Single(monitor.Capture().UsbMatches!));
        monitor.EndUsbSearch();
        Assert.Null(monitor.Capture().UsbMatches);
        Assert.True(monitor.BeginUsbSearch());
        Assert.Empty(monitor.Capture().UsbMatches!);
    }

    [Fact]
    public async Task SharedSlotsWakeupsOtherRadiosAndExistingBusChangesDoNotCount()
    {
        var first = Device("shared", LinkKind.Receiver, 1) with { Connection = LinkState.Offline };
        var next = Device("shared", LinkKind.Receiver, 2);
        var source = new Inventory(first);
        await using var monitor = new DeviceMonitor(source, [], new() { GamepadsEnabled = true }, new Clock());
        await monitor.RefreshAsync();
        Assert.True(monitor.BeginUsbSearch());
        source.Items = [first with { Connection = LinkState.Online }, next, Device("a", LinkKind.Bluetooth),
            Device("b", LinkKind.BluetoothLE), Device("c", LinkKind.GamepadWired), Device("d", LinkKind.GamepadWireless)];
        await monitor.RefreshAsync();
        Assert.Empty(monitor.Capture().UsbMatches!);
        source.Items = [next with { Name = "换了名称" }];
        await monitor.RefreshAsync();
        Assert.Empty(monitor.Capture().UsbMatches!);
        source.Items = [];
        await monitor.RefreshAsync();
        source.Items = [first, next];
        await monitor.RefreshAsync();
        Assert.True(monitor.Capture().UsbMatches!.SetEquals([first.Id, next.Id]));
    }

    [Fact]
    public async Task MergedHiddenAndPausedRoutesUseTheirCardWithoutSavingOrEnablingAnything()
    {
        var wireless = Device("bt", LinkKind.BluetoothLE);
        var cable = Device("wire", LinkKind.Cable);
        var prefs = new Preferences();
        prefs.Groups[cable.Id] = prefs.Groups[wireless.Id] = "group";
        prefs.Devices["group"] = new("原来的别名", Hidden: true, Paused: true);
        var source = new Inventory(wireless);
        await using var monitor = new DeviceMonitor(source, [], prefs, new Clock());
        await monitor.RefreshAsync();
        int writes = 0;
        monitor.SaveRequested += _ => writes++;
        Assert.True(monitor.BeginUsbSearch());
        source.Items = [wireless, cable];
        await monitor.RefreshAsync();
        var snapshot = monitor.Capture();
        Assert.Equal("group", Assert.Single(snapshot.UsbMatches!));
        var card = Assert.Single(snapshot.Cards);
        Assert.Equal("原来的别名", card.Title);
        Assert.True(card.Options.Hidden && card.Paused);
        Assert.Equal(0, writes);
    }

    [Fact]
    public async Task SuspendOrUsbFailureEndsLookupButBluetoothFailureDoesNot()
    {
        var source = new Inventory(Device("prior", LinkKind.Cable));
        await using var monitor = new DeviceMonitor(source, [], new(), new Clock());
        await monitor.RefreshAsync();
        Assert.True(monitor.BeginUsbSearch());
        source.BluetoothError = Failure.Unavailable;
        await monitor.RefreshAsync();
        Assert.Empty(monitor.Capture().UsbMatches!);
        source.UsbError = Failure.Unavailable;
        await monitor.RefreshAsync();
        Assert.Null(monitor.Capture().UsbMatches);
        Assert.False(monitor.BeginUsbSearch());
        source.UsbError = Failure.None;
        await monitor.RefreshAsync();
        Assert.Null(monitor.Capture().UsbMatches);
        Assert.True(monitor.BeginUsbSearch());
        monitor.Suspend();
        Assert.Null(monitor.Capture().UsbMatches);
        Assert.False(monitor.BeginUsbSearch());
    }
}
