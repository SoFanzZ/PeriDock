using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class TaskbarDevicesTests
{
    private readonly Clock clock = new();

    [Fact]
    public void GlanceDoesNotRequireAPinnedTileAndDropsStaleHiddenOfflineAndInterruptedReadings()
    {
        var good = View("first", 61);
        var low = View("second", 8);
        var hidden = View("hidden", 2);
        var listed = new Preferences { Devices = { [good.Device.Id] = new(ShowOnTaskbar: true), [hidden.Device.Id] = new(Hidden: true) } };
        var cards = DeviceLayout.Cards([good, low, hidden,
            View("offline", 1) with { State = LinkState.Offline },
            View("stale", 0) with { Current = [] },
            View("paused", 10) with { Paused = true },
            View("failed", 5) with { Error = Failure.InvalidReport },
            View("removed", 3) with { Discovered = false },
            View("released", 4) with { BusReleased = true }], listed);
        Assert.Equal([8, 61], TaskbarDevices.ForGlance(cards, false).Select(t => t.Percent!.Value));
        Assert.Equal(61, Assert.Single(TaskbarDevices.Select(cards, false)).Percent);
        Assert.Empty(TaskbarDevices.ForGlance(cards, true));
    }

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
    public void UnconfirmedOrRemovedValuesNeverOutrankLiveSamples()
    {
        var good = View("working", 82);
        var sample = good.Current[0];
        var expired = sample with { EvidenceAt = null, Value = sample.Value with { Percent = 1, Part = "missing" } };
        var invalid = sample with { Value = sample.Value with { Percent = -1, Part = "invalid" } };
        var view = good with { Current = [expired, invalid, sample] };
        Assert.Same(sample, view.DisplayReading);
        var removed = View("removed", 0) with { Discovered = false };
        var settings = new Preferences { Devices = { [good.Device.Id] = new(ShowOnTaskbar: true) } };
        var cards = DeviceLayout.Cards([view, removed], settings);
        Assert.Equal(82, DeviceLayout.TrayCard(cards)?.Percent);
        Assert.Equal(82, Assert.Single(TaskbarDevices.Select(cards, false)).Percent);
        Assert.Equal(82, Assert.Single(TaskbarDevices.ForGlance(cards, false)).Percent);
        Assert.Null(removed.Percent);
        Assert.Null((view with { Current = [invalid, expired] }).DisplayReading);
    }

    [Fact]
    public void RemovedWiredChannelDoesNotWinOverTheLiveRadioInAnAssociatedGroup()
    {
        var wired = View("wired", 7, LinkKind.Cable) with { Discovered = false };
        var radio = View("radio", 64, LinkKind.Receiver);
        var settings = new Preferences { Groups = { [wired.Device.Id] = "pair", [radio.Device.Id] = "pair" } };
        var card = Assert.Single(DeviceLayout.Cards([wired, radio], settings));
        Assert.Same(radio, card.Active);
        Assert.Equal(64, card.Percent);
        Assert.Null(card.NoticeBattery);
    }

    [Fact]
    public void TiedReadingsPreferKnownDischargeThenStablePhysicalPosition()
    {
        var view = View("ears", 12);
        var initial = view.Current.Single();
        RecordedCell At(BatteryPosition position, ChargeState charge) => initial with
        {
            Value = initial.Value with { Part = position.ToString(), Position = position, Charge = charge }
        };
        var left = At(BatteryPosition.Left, ChargeState.Discharging);
        var right = At(BatteryPosition.Right, ChargeState.NotCharging);
        var box = At(BatteryPosition.Case, ChargeState.Unknown);
        Assert.Same(left, (view with { Current = [box, right, left] }).DisplayReading);
        Assert.Same(left, (view with { Current = [left, right, box] }).DisplayReading);
        Assert.Same(right, (view with { Current = [box, right] }).DisplayReading);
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
    public void RecoloringKeepsPercentSeverityAndOrderButChangesTheRenderedSelection()
    {
        var a = View("A", 9);
        var b = View("B", 75);
        var settings = new Preferences();
        settings.Devices[a.Device.Id] = new(ShowOnTaskbar: true, TaskbarColor: 0xAE47A9);
        settings.Devices[b.Device.Id] = new(ShowOnTaskbar: true, TaskbarColor: 0x158EFC);
        var original = TaskbarDevices.Select(DeviceLayout.Cards([a, b], settings), false);
        Assert.True(original[0].Low && original[0].Critical);
        Assert.Equal(0xAE47A9, original[0].TaskbarColor);
        Assert.Equal(0x158EFC, original[1].TaskbarColor);
        settings.Devices[a.Device.Id] = settings.For(a.Device.Id) with { TaskbarColor = null };
        var updated = TaskbarDevices.Select(DeviceLayout.Cards([a, b], settings), false);
        Assert.NotEqual(original[0], updated[0]);
        Assert.Equal(original[0] with { TaskbarColor = null }, updated[0]);
        Assert.Equal(original[1], updated[1]);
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
            view with { Current = [new(clock.Cell(null) with { Tier = BatteryTier.Low }, null)] },
            view with { Current = [new(clock.Cell(null) with { Tier = BatteryTier.Low }, clock.GetUtcNow())], Discovered = false },
            view with { Current = [new(clock.Cell(null) with { Volts = 0 }, clock.GetUtcNow())] },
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
    public async Task ReturningReceiverRestoresTheSamePinnedReadingWithoutWaitingForOtherDevices()
    {
        var radio = View("radio", 54, LinkKind.Receiver).Device with { Connection = LinkState.Unknown };
        var cable = View("usb", 99, LinkKind.Cable).Device;
        var keys = View("keys", 41).Device with { Kind = DeviceKind.Keyboard };
        var settings = new Preferences
        {
            Groups = { [radio.Id] = "pair", [cable.Id] = "pair" },
            Devices =
            {
                ["pair"] = new("鼠标", ShowOnTaskbar: true, TaskbarRank: 1, TaskbarColor: 0x123456),
                [keys.Id] = new(ShowOnTaskbar: true, TaskbarRank: 2)
            }
        };
        var keyboard = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var mouse = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool asleep = false, waking = false;
        var adapter = new TestBrand((device, token) =>
        {
            if (waking) return (device == radio ? mouse : keyboard).Task.WaitAsync(token);
            return Task.FromResult(device == radio && asleep
                ? Observation.Fault(Failure.Disconnected, LinkState.Offline)
                : Observation.Report(clock.Cell(device == radio ? 54 : 41)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(radio, keys), [adapter], settings, clock);
        IReadOnlyList<TaskbarDevice> Tiles() => TaskbarDevices.Select(monitor.Capture().Cards, false);
        await monitor.RefreshAsync();
        var before = Tiles();
        Assert.Equal(["pair", keys.Id], before.Select(t => t.Id));
        clock.AdvanceSeconds(75);
        asleep = true;
        await monitor.RefreshAsync(true, "pair");
        Assert.Equal(keys.Id, Assert.Single(Tiles()).Id);

        // The mouse wakes with an unchanged percentage. Render from Changed,
        // before the slower keyboard allows the refresh to finish.
        clock.AdvanceSeconds(2);
        waking = true;
        var restored = new TaskCompletionSource<IReadOnlyList<TaskbarDevice>>(TaskCreationOptions.RunContinuationsAsynchronously);
        monitor.Changed += () =>
        {
            var tiles = Tiles();
            if (tiles.Count == 2) restored.TrySetResult(tiles);
        };
        var refresh = monitor.RefreshAsync(true);
        try
        {
            Assert.False(restored.Task.IsCompleted);
            mouse.SetResult(Observation.Report(clock.Cell(54)));
            var after = await restored.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.False(refresh.IsCompleted);
            Assert.Equal(before, after);
        }
        finally
        {
            keyboard.TrySetResult(Observation.Report(clock.Cell(41)));
            await refresh;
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
        Assert.Equal(new TaskbarDevice(view.Device.Id, "耳机", DeviceKind.Headset, percent, left, low, critical, LinkKind.BluetoothLE)
            { HistoryChannel = view.Device.Id, HistoryPart = "left" }, item);
        Assert.Equal(charging, item.Charging);
    }

    [Theory]
    [InlineData(ChargeState.Charging, ChargeState.Discharging, true)]
    [InlineData(ChargeState.Charging, ChargeState.Unknown, true)]
    [InlineData(ChargeState.Charging, ChargeState.Charging, false)]
    [InlineData(ChargeState.Full, ChargeState.Full, false)]
    public void AChargingEarDoesNotMaskTheOtherEarInOverflow(ChargeState left, ChargeState right, bool warning)
    {
        var view = View("headset", 5);
        var now = clock.GetUtcNow();
        RecordedCell[] cells =
        [
            new(clock.Cell(5, "a", left, Origin.Gatt) with { Position = BatteryPosition.Left }, now),
            new(clock.Cell(12, "b", right, Origin.Gatt) with { Position = BatteryPosition.Right }, now)
        ];
        view = view with { Device = view.Device with { Kind = DeviceKind.Headset }, Current = cells, Last = cells };
        var settings = new Preferences();
        settings.Devices[view.Device.Id] = new(ShowOnTaskbar: true);
        settings.Alerts[view.Device.Id + "/b"] = AlertSeverity.Low;
        var cards = DeviceLayout.Cards([view], settings);
        var items = TaskbarDevices.Select(cards, false);
        var tile = Assert.Single(items);
        Assert.Equal((5, left, BatteryPosition.Left), (tile.Percent, tile.Charge, tile.Position));
        Assert.False(tile.Warning);
        Assert.False(TaskbarDevices.OverflowWarning(items, 1));
        Assert.Equal(warning, TaskbarDevices.OverflowWarning(items, 0));
        var row = Assert.Single(TaskbarDevices.Overflow(items, 0));
        Assert.Equal(row, TaskbarDevices.OverflowMinimum(items, 0));
        Assert.Null(TaskbarDevices.OverflowMinimum(items, 1));
        Assert.Equal(warning ? (12, right, BatteryPosition.Right) : (5, left, BatteryPosition.Left),
            (row.Percent, row.Charge, row.Position));
        Assert.Equal(warning, row.Warning);
        var card = Assert.Single(cards);
        if (right == ChargeState.Discharging)
        {
            Assert.Equal(BatteryPosition.Right, card.NoticeBattery?.Position);
            Assert.Equal(AlertSeverity.Low, card.LastNotice);
            Assert.Equal(LowNotice.AlreadySent, Alerts.Explain(card.NoticeBattery!, card.Options, card.LastNotice, now));
        }
        else Assert.Equal(BatteryPosition.Left, card.NoticeBattery?.Position);
    }

    [Fact]
    public void MissingEvidenceOrAnInterfaceHandoffCannotCauseALowNotification()
    {
        var view = View("A", 7);
        var now = clock.GetUtcNow();
        var settings = new Preferences();
        var sink = new Notifications();
        foreach (var unusable in new[]
        {
            view with { BusReleased = true },
            view with { Current = [new(clock.Cell(7), null)] },
            view with { Current = [new(clock.Cell(7), now.AddMinutes(1))] }
        })
        {
            var card = Assert.Single(DeviceLayout.Cards([unusable], settings));
            Assert.False(Alerts.Review(card, settings, sink, now));
        }
        Assert.Empty(sink.Sent);
        Assert.Empty(settings.Alerts);
    }

    [Fact]
    public void MergedCardFollowsActiveTransportAndSplitRestoresPreviousChoices()
    {
        var radio = View("radio", 12);
        clock.Advance();
        var cable = View("cable", 44, LinkKind.Cable);
        var settings = new Preferences();
        settings.Devices[radio.Device.Id] = new("primary", ShowOnTaskbar: true, TaskbarColor: 0x123456);
        settings.Devices[cable.Device.Id] = new("secondary", TaskbarColor: 0x9461E7);
        var cards = DeviceLayout.Cards([radio, cable], settings);
        DeviceLayout.Merge(settings, cards[0], cards[1]);
        var merged = DeviceLayout.Cards([radio, cable], settings);
        var item = Assert.Single(TaskbarDevices.Select(merged, false));
        Assert.Equal("primary", item.Title);
        Assert.Equal(0x123456, item.TaskbarColor);
        Assert.Equal(44, item.Percent);
        Assert.Equal(item, Assert.Single(TaskbarDevices.Select(DeviceLayout.Cards([cable], settings), false)));
        DeviceLayout.Split(settings, Assert.Single(merged));
        Assert.Equal(0x9461E7, settings.For(cable.Device.Id).TaskbarColor);
        var split = TaskbarDevices.Select(DeviceLayout.Cards([radio, cable], settings), false);
        Assert.Equal(cable.Device.Id, item.HistoryChannel);
        Assert.Equal(item with { Percent = 12, Low = true, Link = radio.Device.Link, HistoryChannel = radio.Device.Id }, Assert.Single(split));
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
        settings.Devices[group] = new(ShowOnTaskbar: true, TaskbarColor: 0x123456, TaskbarRank: 1);
        DeviceLayout.Split(settings, Assert.Single(DeviceLayout.Cards([a, b], settings)));
        var split = DeviceLayout.Cards([a, b], settings);
        Assert.Equal(2, split.Count);
        Assert.Equal(group, Assert.Single(TaskbarDevices.Select(split, false)).Id);
        Assert.Equal(0x123456, Assert.Single(split, c => c.Id == group).Options.TaskbarColor);
        Assert.Null(Assert.Single(split, c => c.Id != group).Options.TaskbarColor);
        Assert.Null(Assert.Single(split, c => c.Id != group).Options.TaskbarRank);
    }
}
