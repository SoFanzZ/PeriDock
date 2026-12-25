using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class TaskbarDevicesTests
{
    private readonly Clock clock = new();

    private ChannelView View(string name, int percent, LinkKind link = LinkKind.BluetoothLE)
    {
        var endpoint = new Endpoint(new(name, link), name, DeviceKind.Mouse, LinkState.Online);
        var sample = new RecordedCell(clock.Cell(percent), clock.GetUtcNow());
        return new(endpoint, LinkState.Online, Failure.None, [sample], [sample], false);
    }

    [Fact]
    public async Task ExistingSettingsOptOutAndIndependentChoicesSurviveRestart()
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-test-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            File.WriteAllText(store.FilePath, """{"schema":2,"pinned":"A","devices":{"A":{"alias":"键盘"}}}""");
            var old = store.Load();
            Assert.Equal(LoadStatus.Loaded, old.Status);
            Assert.False(old.Value.For("A").ShowOnTaskbar);
            await using var monitor = new DeviceMonitor(new Inventory(), [], old.Value, clock);
            monitor.SaveRequested += store.Save;
            monitor.Configure("A", old.Value.For("A") with { ShowOnTaskbar = true });
            monitor.Configure("B", new(ShowOnTaskbar: true));
            var saved = store.Load().Value;
            Assert.True(saved.For("A").ShowOnTaskbar);
            Assert.True(saved.For("B").ShowOnTaskbar);
            monitor.Configure("B", saved.For("B") with { ShowOnTaskbar = false });
            var restored = new JsonSettings(directory.FullName).Load().Value;
            Assert.Equal(new DeviceSettings(Alias: "键盘", ShowOnTaskbar: true), restored.For("A"));
            Assert.False(restored.For("B").ShowOnTaskbar);
            Assert.Equal("A", restored.Pinned);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void StableOrderIgnoresPanelBatterySortAndTrayPin()
    {
        var a = View("A", 100);
        var b = View("B", 0);
        var c = View("C", 20);
        var d = View("D", 50);
        var tray = View("tray", 90);
        var settings = new Preferences { Pinned = tray.Device.Id };
        settings.Devices[a.Device.Id] = new("same", ShowOnTaskbar: true);
        settings.Devices[b.Device.Id] = new("same", ShowOnTaskbar: true);
        settings.Devices[c.Device.Id] = new("alpha", ShowOnTaskbar: true);
        settings.Devices[d.Device.Id] = new("zulu", Order: 1, ShowOnTaskbar: true);
        var cards = DeviceLayout.Cards([b, a, tray, d, c], settings);
        Assert.Equal(b.Device.Id, cards[0].Id);
        var selected = TaskbarDevices.Select(cards, false);
        Assert.Equal([d.Device.Id, c.Device.Id, a.Device.Id, b.Device.Id], selected.Select(x => x.Id));
        Assert.Equal([50, 20, 100, 0], selected.Select(x => x.Percent));
        Assert.Equal(tray.Device.Id, DeviceLayout.TrayCard(cards)?.Id);
        Assert.Empty(TaskbarDevices.Select(cards, true));
    }

    [Fact]
    public void PausedHiddenDisconnectedAndUnverifiedReadingsNeverAppear()
    {
        var view = View("A", 45);
        var card = Assert.Single(DeviceLayout.Cards([view], new Preferences()));
        Assert.Empty(TaskbarDevices.Select([card], false));
        var options = new DeviceSettings(ShowOnTaskbar: true);
        card = card with { Options = options };
        Assert.Single(TaskbarDevices.Select([card], false));
        Assert.Empty(TaskbarDevices.Select([card with { Options = options with { Hidden = true } }], false));
        Assert.Empty(TaskbarDevices.Select([card with { Options = options with { Paused = true } }], false));
        ChannelView[] unavailable =
        [
            view with { Paused = true }, view with { BusReleased = true },
            view with { State = LinkState.Offline }, view with { State = LinkState.Unknown },
            view with { Error = Failure.Disconnected }, view with { Error = Failure.Cached },
            view with { Current = [new(clock.Cell(101), clock.GetUtcNow())] },
            view with { Current = [new(clock.Cell(null) with { Tier = BatteryTier.Low }, clock.GetUtcNow())] },
            view with { Current = [new(clock.Cell(45), null)] }
        ];
        foreach (var active in unavailable)
            Assert.Empty(TaskbarDevices.Select([card with { Active = active }], false));
    }

    [Fact]
    public void AFullPercentageOrExternalPowerIsNotAChargingOrFullReport()
    {
        var view = View("keyboard", 100);
        var options = new Preferences();
        options.Devices[view.Device.Id] = new(ShowOnTaskbar: true);
        foreach (var state in new[] { ChargeState.Unknown, ChargeState.NotCharging, ChargeState.Charging, ChargeState.Full })
        {
            var cell = clock.Cell(100) with { Power = PowerSource.External, Charge = state };
            var route = view with { Current = [new(cell, clock.GetUtcNow())] };
            var device = Assert.Single(TaskbarDevices.Select(DeviceLayout.Cards([route], options), false));
            Assert.Equal(state == ChargeState.Charging, device.Charging);
            Assert.Equal(state == ChargeState.Full, device.Full);
        }
    }

    [Fact]
    public void ExpiredReadingsDisappearWithoutRemovingTheSelection()
    {
        var device = View("A", 25).Device;
        var settings = new Preferences();
        settings.Devices[device.Id] = new(ShowOnTaskbar: true);
        var telemetry = new Telemetry(time: clock);
        Assert.True(telemetry.Apply(Observation.Report(clock.Cell(25)), clock.GetUtcNow()));
        clock.Advance(11);
        var stale = telemetry.View(device, false, clock.GetUtcNow());
        Assert.True(stale.Stale);
        Assert.Empty(TaskbarDevices.Select(DeviceLayout.Cards([stale], settings), false));
        Assert.True(telemetry.Apply(Observation.Report(clock.Cell(24)), clock.GetUtcNow()));
        var fresh = telemetry.View(device, false, clock.GetUtcNow());
        Assert.Equal(24, Assert.Single(TaskbarDevices.Select(DeviceLayout.Cards([fresh], settings), false)).Percent);
    }

    [Theory]
    [InlineData(30, ChargeState.NotCharging, ChargeState.Charging, false, true, false)]
    [InlineData(15, ChargeState.Charging, ChargeState.Unknown, true, true, true)]
    [InlineData(31, ChargeState.Unknown, ChargeState.Charging, false, false, false)]
    public void ChargeAndThresholdsFollowOnlyTheLowestValidPart(int percent, ChargeState left, ChargeState right,
        bool charging, bool low, bool critical)
    {
        var view = View("A", 80);
        var now = clock.GetUtcNow();
        RecordedCell[] cells =
        [
            new(clock.Cell(80, "right", right), now), new(clock.Cell(-1, "invalid"), now),
            new(clock.Cell(percent, "left", left), now)
        ];
        view = view with { Device = view.Device with { Kind = DeviceKind.Headset }, Current = cells, Last = cells };
        var settings = new Preferences();
        settings.Devices[view.Device.Id] = new("耳机", Low: 30, Critical: 15, ShowOnTaskbar: true);
        var item = Assert.Single(TaskbarDevices.Select(DeviceLayout.Cards([view], settings), false));
        Assert.Equal(new TaskbarDevice(view.Device.Id, "耳机", DeviceKind.Headset, percent, left, low, critical, LinkKind.BluetoothLE), item);
        Assert.Equal(charging, item.Charging);
    }

    [Fact]
    public void MergedCardFollowsActiveTransportAndSplitRestoresPreviousChoices()
    {
        var radio = View("radio", 12);
        clock.Advance();
        var cable = View("cable", 44, LinkKind.Cable);
        var settings = new Preferences();
        settings.Devices[radio.Device.Id] = new("primary", ShowOnTaskbar: true);
        settings.Devices[cable.Device.Id] = new("secondary");
        var cards = DeviceLayout.Cards([radio, cable], settings);
        DeviceLayout.Merge(settings, cards[0], cards[1]);
        var merged = DeviceLayout.Cards([radio, cable], settings);
        var item = Assert.Single(TaskbarDevices.Select(merged, false));
        Assert.Equal("primary", item.Title);
        Assert.Equal(44, item.Percent);
        Assert.Equal(item, Assert.Single(TaskbarDevices.Select(DeviceLayout.Cards([cable], settings), false)));
        DeviceLayout.Split(settings, Assert.Single(merged));
        var split = TaskbarDevices.Select(DeviceLayout.Cards([radio, cable], settings), false);
        Assert.Equal(item with { Percent = 12, Low = true, Link = radio.Device.Link }, Assert.Single(split));
    }

    [Fact]
    public void SplittingConfirmedIdentityDoesNotSelectAnExtraDevice()
    {
        var a = View("radio", 25);
        var b = View("cable", 25, LinkKind.Cable);
        a = a with { Device = a.Device with { ConfirmedIdentity = "unit" } };
        b = b with { Device = b.Device with { ConfirmedIdentity = "unit" } };
        var settings = new Preferences();
        var group = DeviceLayout.GroupOf(a.Device, settings);
        settings.Devices[group] = new(ShowOnTaskbar: true);
        DeviceLayout.Split(settings, Assert.Single(DeviceLayout.Cards([a, b], settings)));
        var split = DeviceLayout.Cards([a, b], settings);
        Assert.Equal(2, split.Count);
        Assert.Equal(group, Assert.Single(TaskbarDevices.Select(split, false)).Id);
    }
}
