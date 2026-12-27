using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class OldConnectionTests
{
    private static readonly Endpoint Saved = new(new("missing", LinkKind.BluetoothLE), "测试键盘", DeviceKind.Keyboard, LinkState.Offline);
    private static readonly DeviceSettings Options = new("之前的键盘", DriverUrl: "https://example.org/old", Low: 34);

    private sealed class Store : ISettingsStore
    {
        public bool Fail { get; set; }
        public int Calls { get; private set; }
        public Preferences Value { get; private set; } = new();
        public LoadedSettings Load() => new(Value.Copy(), LoadStatus.Loaded);
        public void Save(Preferences value)
        {
            if (Fail) throw new IOException("test");
            Calls++;
            Value = value.Copy();
        }
    }

    private static Preferences Prior(Clock clock)
    {
        var p = new Preferences { HistoryEnabled = true, Theme = ColorTheme.Iris };
        p.Devices[Saved.Id] = Options;
        p.KnownConnections[Saved.Id] = new(DeviceKind.Keyboard, Vendor.Other, null);
        p.OfflineLevels[Saved.Id] = 21;
        p.Last[Saved.Id] = [new(clock.Cell(91), clock.GetUtcNow())];
        p.PanelPositions[Saved.Id] = new(Connected: 4);
        p.Alerts[Saved.Id + "/main"] = AlertSeverity.Low;
        return p;
    }

    [Fact]
    public async Task OnlyTheConfirmedInactiveConnectionChangesAndAnOldTicketCannotBeReused()
    {
        var clock = new Clock();
        var prefs = Prior(clock);
        var other = new ChannelKey("another", LinkKind.Cable);
        prefs.Devices[other.Id] = new("另外的鼠标");
        prefs.Alerts[other.Id + "/main"] = AlertSeverity.Critical;
        var store = new Store();
        await using var writer = new SettingsWriter(store);
        await using var monitor = new DeviceMonitor(new Inventory(), [], prefs, clock);
        Assert.Empty(monitor.OldConnections());
        await monitor.RefreshAsync();
        var ticket = Assert.Single(monitor.OldConnections(), c => c.Name == Options.Alias);
        Assert.Equal(clock.GetUtcNow(), ticket.LastReading);
        Assert.Equal(LinkKind.BluetoothLE, ticket.Link);
        Assert.True(ticket.HasPreferences);
        Assert.Equal(0, store.Calls);
        Assert.True(monitor.ForgetConnection(ticket, writer));
        Assert.False(monitor.ForgetConnection(ticket, writer));
        Assert.Equal(1, store.Calls);
        foreach (var state in new[] { monitor.Settings, store.Value })
        {
            Assert.Equal("另外的鼠标", Assert.Single(state.Devices).Value.Alias);
            Assert.Empty(state.OfflineLevels);
            Assert.Empty(state.Last);
            Assert.Empty(state.PanelPositions);
            Assert.Empty(state.KnownConnections);
            Assert.Equal(other.Id + "/main", Assert.Single(state.Alerts).Key);
            Assert.True(state.HistoryEnabled);
            Assert.Equal(ColorTheme.Iris, state.Theme);
        }
        Assert.Equal("另外的鼠标", Assert.Single(monitor.RememberedConnections()).Title);
    }

    [Theory]
    [InlineData("edited")]
    [InlineData("reappeared")]
    [InlineData("pinned")]
    [InlineData("same-bus")]
    [InlineData("suspended")]
    [InlineData("bound")]
    [InlineData("scan-failed")]
    public async Task ChangesAfterSelectionCancelRemoval(string change)
    {
        var clock = new Clock();
        var other = new Endpoint(new("other", LinkKind.Cable), "测试键盘", DeviceKind.Keyboard, LinkState.Online);
        var source = new Inventory(other);
        var store = new Store();
        await using var writer = new SettingsWriter(store);
        await using var monitor = new DeviceMonitor(source, [], Prior(clock), clock);
        await monitor.RefreshAsync();
        var ticket = Assert.Single(monitor.OldConnections());
        switch (change)
        {
            case "pinned": monitor.Pin(Saved.Id); break;
            case "edited": monitor.Configure(Saved.Id, Options with { Low = 42 }); break;
            case "reappeared": source.Items = [Saved]; await monitor.RefreshAsync(); break;
            case "same-bus": source.Items = [other with { Key = new("missing", LinkKind.Usb) }]; await monitor.RefreshAsync(); break;
            case "bound": Assert.True(monitor.TryMerge(other.Id, Saved.Id)); break;
            case "suspended": monitor.Suspend(); break;
            case "scan-failed": source.BluetoothError = Failure.Timeout; await monitor.RefreshAsync(); break;
        }
        Assert.False(monitor.ForgetConnection(ticket, writer));
        Assert.Equal(0, store.Calls);
        Assert.True(monitor.Settings.Devices.ContainsKey(Saved.Id));
        if (change != "edited") Assert.Empty(monitor.OldConnections());
    }

    [Fact]
    public async Task APartialScanOnlyAllowsCleanupForSuccessfullyScannedTransports()
    {
        var clock = new Clock();
        var source = new Inventory { UsbError = Failure.Timeout };
        var prefs = Prior(clock);
        prefs.Devices[new ChannelKey("cable", LinkKind.Cable).Id] = new("旧有线连接");
        prefs.Devices[new ChannelKey(new string('A', 32), LinkKind.GamepadWireless).Id] = new("未开启的手柄");
        await using var monitor = new DeviceMonitor(source, [], prefs, clock);
        await monitor.RefreshAsync();
        Assert.Equal(LinkKind.BluetoothLE, Assert.Single(monitor.OldConnections()).Link);
        source.UsbError = Failure.None;
        source.BluetoothError = Failure.Timeout;
        await monitor.RefreshAsync();
        Assert.Equal(LinkKind.Cable, Assert.Single(monitor.OldConnections()).Link);
    }

    [Fact]
    public async Task OtherSessionsAndFailedWritesCannotRemoveAnEntry()
    {
        var clock = new Clock();
        var prefs = Prior(clock);
        await using var monitor = new DeviceMonitor(new Inventory(), [], prefs, clock);
        await using var other = new DeviceMonitor(new Inventory(), [], prefs, clock);
        await monitor.RefreshAsync();
        await other.RefreshAsync();
        var ticket = Assert.Single(monitor.OldConnections());
        var store = new Store { Fail = true };
        await using var writer = new SettingsWriter(store);
        Assert.False(other.ForgetConnection(ticket, writer));
        Assert.Throws<IOException>(() => monitor.ForgetConnection(ticket, writer));
        Assert.Equal(Options, monitor.Settings.For(Saved.Id));
        Assert.Single(monitor.OldConnections());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForgettingAReceiverChildNeverErasesTheReplacementPairing(bool stillMapped)
    {
        var prefs = new Preferences();
        var slot = new ChannelKey("receiver", LinkKind.Receiver, 1);
        var original = slot with { Child = new string('A', 32) };
        string current = stillMapped ? original.Child! : new string('B', 32);
        prefs.Bindings[slot.Id] = current;
        prefs.Devices[original.Id] = Options;
        await using var monitor = new DeviceMonitor(new Inventory(), [], prefs, new Clock());
        await monitor.RefreshAsync();
        await using var writer = new SettingsWriter(new Store());
        Assert.True(monitor.ForgetConnection(Assert.Single(monitor.OldConnections()), writer));
        if (stillMapped) Assert.Empty(monitor.Settings.Bindings);
        else Assert.Equal(current, monitor.Settings.Bindings[slot.Id]);
    }
}
