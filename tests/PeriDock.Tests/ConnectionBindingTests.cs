using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ConnectionBindingTests
{
    private static readonly Endpoint Cable = new(new("wired", LinkKind.Cable),
        "OS name not persisted", DeviceKind.Mouse, LinkState.Unknown, Vendor.Atk, Label: "Mouse model");
    private static readonly Endpoint Radio = new(new("receiver", LinkKind.Receiver, 1),
        "OS name not persisted", DeviceKind.Mouse, LinkState.Unknown, Vendor.Atk, Label: "Receiver");
    private readonly Clock clock = new();

    private Observation Reading(Endpoint device) => Observation.Report(device.Link == LinkKind.Cable
        ? clock.Cell(64, charge: ChargeState.Charging) : clock.Cell(59));

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task BindingRejectsAReplacedSessionOrEditedSettingsOnEitherSide(bool primary, bool replug)
    {
        var inventory = new Inventory(Cable, Radio);
        await using var monitor = new DeviceMonitor(inventory, [], new(), clock);
        await monitor.RefreshAsync();
        DeviceCard Card(Endpoint device) => monitor.Snapshot().Single(c => c.Id == device.Id);
        var request = new ConnectionBinding(Card(Cable), Card(Radio), new("old choice"));
        var target = primary ? Cable : Radio;
        if (replug)
        {
            inventory.Remove(new(target.BusId));
            await monitor.RefreshAsync();
        }
        else monitor.Configure(target.Id, new("new preference"));
        int saves = 0;
        monitor.SaveRequested += _ => saves++;
        Assert.False(monitor.TryMerge(request));
        Assert.Equal(0, saves);
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.Equal(replug ? null : "new preference", Card(target).Options.Alias);
        Assert.True(monitor.TryMerge(new ConnectionBinding(Card(Cable), Card(Radio), Card(target).Options)));
        Assert.Single(monitor.Snapshot());
        Assert.Equal(1, saves);
    }

    [Fact]
    public async Task ANewReadingDoesNotInvalidateAReviewedBinding()
    {
        int level = 81;
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(level))));
        await using var monitor = new DeviceMonitor(new Inventory(Cable, Radio), [adapter], new(), clock);
        await monitor.RefreshAsync();
        var first = monitor.Snapshot();
        var request = new ConnectionBinding(first[0], first[1], new("shared"));
        level = 76;
        clock.Advance(5);
        await monitor.RefreshAsync(force: true);
        Assert.All(monitor.Snapshot(), c => Assert.Equal(76, c.Percent));
        Assert.True(monitor.TryMerge(request));
        Assert.Equal("shared", Assert.Single(monitor.Snapshot()).Options.Alias);
    }

    [Fact]
    public async Task AStaleGroupCannotDetachOrSplitTheUsersNewSelection()
    {
        var ble = new Endpoint(new("ble", LinkKind.BluetoothLE), "mouse", DeviceKind.Mouse, LinkState.Online);
        var inventory = new Inventory(Cable, Radio, ble);
        await using var monitor = new DeviceMonitor(inventory, [], new(), clock);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryMerge(Cable.Id, Radio.Id));
        var pair = monitor.Snapshot().Single(c => c.Id == Cable.Id);
        Assert.True(monitor.TryMerge(Cable.Id, ble.Id));
        Assert.False(monitor.TrySplit(pair));
        var three = Assert.Single(monitor.Snapshot());
        inventory.Remove(new(Radio.BusId));
        await monitor.RefreshAsync();
        Assert.False(monitor.TryDetach(three, Radio.Id));
        Assert.False(monitor.TrySplit(three));
        var current = Assert.Single(monitor.Snapshot());
        Assert.True(monitor.TryDetach(current, Radio.Id));
        Assert.True(monitor.TrySplit(monitor.Snapshot().Single(c => c.CanSplit)));
        Assert.Equal(3, monitor.Snapshot().Count);
    }

    [Fact]
    public async Task DismissalIsBoundedPairScopedAndSurvivesRestartWithoutSavingTheIdentityHint()
    {
        string hint = new('C', 32);
        var cable = Cable with { ContainerHint = hint };
        var peer = new Endpoint(new("other", LinkKind.BluetoothLE), "Same alias", DeviceKind.Mouse,
            LinkState.Online, Vendor.Atk) { ContainerHint = hint };
        var directory = Directory.CreateTempSubdirectory("PeriDock-association-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            var settings = new Preferences();
            const int maxPairs = 128;
            for (int i = 0; i < maxPairs; i++)
                settings.DismissedAssociations.Add(DeviceAssociations.SuggestionKey("prior", $"other-{i}"));
            await using var monitor = new DeviceMonitor(new Inventory(cable, peer), [], settings, clock);
            monitor.SaveRequested += store.Save;
            await monitor.RefreshAsync();
            Assert.False(monitor.DismissAssociation(cable.Id, "missing"));
            Assert.True(monitor.DismissAssociation(cable.Id, peer.Id));
            Assert.True(monitor.DismissAssociation(peer.Id, cable.Id));
            var after = store.Load().Value;
            string key = DeviceAssociations.SuggestionKey(peer.Id, cable.Id);
            Assert.Equal(maxPairs, after.DismissedAssociations.Count);
            Assert.Equal(key, after.DismissedAssociations[^1]);
            Assert.DoesNotContain(key, settings.DismissedAssociations);
            Assert.DoesNotContain(settings.DismissedAssociations[0], after.DismissedAssociations);
            Assert.DoesNotContain(hint, File.ReadAllText(store.FilePath), StringComparison.Ordinal);
            Assert.Empty(after.Groups);
            Assert.Throws<InvalidDataException>(() => store.Save(after with { DismissedAssociations = [key, key] }));
            Assert.Throws<InvalidDataException>(() => store.Save(after with { DismissedAssociations = [cable.Id] }));
            Assert.Throws<InvalidDataException>(() => store.Save(after with
                { DismissedAssociations = [.. after.DismissedAssociations, settings.DismissedAssociations[0]] }));
            await using var next = new DeviceMonitor(new Inventory(cable, peer), [], after, clock);
            await next.RefreshAsync();
            Assert.True(next.TryMerge(peer.Id, cable.Id));
            Assert.True(next.TryUndoBinding(out _));
            Assert.Contains(key, next.Settings.DismissedAssociations);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public async Task SuggestedMergeRechecksBothDirectionsAtConfirmation()
    {
        string hint = new('C', 32), radio = new('D', 32);
        var cable = Cable with { ContainerHint = hint };
        var ble = new Endpoint(new("ble", LinkKind.BluetoothLE), "First", DeviceKind.Mouse,
            LinkState.Online, Vendor.Atk) { ContainerHint = hint, RadioHint = radio };
        var classic = ble with { Key = new("classic", LinkKind.Bluetooth), ContainerHint = null };
        var inventory = new Inventory(cable, ble);
        await using var monitor = new DeviceMonitor(inventory, [], new(), clock);
        await monitor.RefreshAsync();
        var cards = monitor.Snapshot();
        Assert.Equal(ble.Id, DeviceAssociations.Suggest(cards.Single(c => c.Id == cable.Id), cards)?.Id);
        inventory.Items = [cable, ble, classic];
        await monitor.RefreshAsync();
        Assert.False(monitor.TryMerge(cable.Id, ble.Id, requireSuggestion: true));
        Assert.False(monitor.TryMerge(ble.Id, cable.Id, requireSuggestion: true));
        Assert.False(monitor.DismissAssociation(cable.Id, ble.Id));
        Assert.Empty(monitor.Settings.Groups);
        Assert.True(monitor.TryMerge(cable.Id, ble.Id));
    }

    [Fact]
    public async Task ConfirmedMismatchIsLimitedToTheReviewedPairAndKindsRegardlessOfSettingsOwner()
    {
        var keyboard = Radio with { Kind = DeviceKind.Keyboard };
        var second = keyboard with { Key = new("other", LinkKind.Receiver) };
        await using var monitor = new DeviceMonitor(new Inventory(Cable, keyboard, second), [], new(), clock);
        await monitor.RefreshAsync();
        var cards = monitor.Snapshot().ToDictionary(c => c.Id, StringComparer.Ordinal);
        var consent = DeviceAssociations.GetConflict(cards[Cable.Id], cards[keyboard.Id]);
        Assert.NotNull(consent);
        Assert.False(monitor.TryMerge(Cable.Id, keyboard.Id, new("拒绝")));
        Assert.False(monitor.TryMerge(Cable.Id, second.Id, new("拒绝"), consent));
        var changed = keyboard with { Kind = DeviceKind.Headset };
        await using var updated = new DeviceMonitor(new Inventory(Cable, changed), [], new(), clock);
        await updated.RefreshAsync();
        Assert.False(updated.TryMerge(Cable.Id, changed.Id, new("拒绝"), consent));
        Assert.Empty(updated.Settings.Groups);
        Assert.Empty(monitor.Settings.Groups);
        Assert.Empty(monitor.Settings.Devices);
        Assert.True(monitor.TryMerge(keyboard.Id, Cable.Id, new("保留所选"), consent));
        Assert.Equal("保留所选", monitor.Settings.For(keyboard.Id).Alias);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyOneModeEverPresentAtOnceSurvivesRestartAndSplit(bool keepRadio)
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-bind-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            var custom = new DeviceSettings("工作鼠标", ShowOnTaskbar: true, TaskbarColor: 0x4488AA, Low: 45);
            var legacy = new Preferences { Pinned = Radio.Id };
            legacy.Devices[Radio.Id] = custom;
            legacy.Last[Radio.Id] = [new(clock.Cell(12), clock.GetUtcNow())];
            store.Save(legacy);
            var brand = new TestBrand((device, _) => Task.FromResult(Reading(device)));
            string primary = keepRadio ? Radio.Id : Cable.Id;
            var choice = keepRadio ? custom : new DeviceSettings("新的设置", Low: 25);
            await using (var wired = new DeviceMonitor(new Inventory(Cable), [brand], store.Load().Value, clock))
            {
                wired.SaveRequested += store.Save;
                await wired.RefreshAsync();
                var old = Assert.Single(wired.RememberedConnections());
                Assert.False(old.Online);
                Assert.Null(old.Percent);
                Assert.Empty(old.Active.Last);
                Assert.Empty(old.Active.Current);
                Assert.Equal(LinkKind.Receiver, old.Device.Link);
                Assert.Equal(custom, old.Options);
                var live = Assert.Single(wired.Snapshot());
                Assert.Equal(Cable.Id, live.Id);
                Assert.True(wired.TryMerge(new ConnectionBinding(keepRadio ? old : live, keepRadio ? live : old, choice)));
                Assert.Null(Assert.Single(wired.Snapshot()).ConfirmedBattery);
                await wired.RefreshAsync();
                var joined = Assert.Single(wired.Snapshot());
                Assert.Empty(wired.RememberedConnections());
                Assert.Equal(1, joined.UndiscoveredChannels);
                Assert.Equal(LinkKind.Receiver, Assert.Single(joined.MissingLinks));
                Assert.True(joined.CanSplit && joined.Pinned);
                Assert.Equal(primary, joined.Id);
                Assert.Equal(choice, joined.Options);
                Assert.Equal(64, joined.Percent);
                Assert.Equal(ChargeState.Charging, joined.ConfirmedBattery!.Charge);
                Assert.Equal(keepRadio, TaskbarDevices.Select([joined], false).Any());
                Assert.False(wired.TryMerge(primary, Radio.Id, custom));
            }
            Assert.DoesNotContain("OS name", File.ReadAllText(store.FilePath), StringComparison.Ordinal);
            await using var wireless = new DeviceMonitor(new Inventory(Radio), [brand], store.Load().Value, clock);
            await wireless.RefreshAsync();
            var restored = Assert.Single(wireless.Snapshot());
            Assert.Equal(primary, restored.Id);
            Assert.Equal(LinkKind.Cable, Assert.Single(restored.MissingLinks));
            Assert.Equal(choice, restored.Options);
            Assert.Equal(59, restored.Percent);
            Assert.Equal(ChargeState.NotCharging, restored.ConfirmedBattery!.Charge);
            Assert.Empty(wireless.RememberedConnections());
            wireless.Split(primary);
            Assert.Equal(custom, Assert.Single(wireless.Snapshot()).Options);
            var other = Assert.Single(wireless.RememberedConnections());
            Assert.Equal(Cable.Id, other.Id);
            Assert.Equal(keepRadio ? "Mouse model" : choice.Alias, other.Title);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WiredReportWinsWhileLiveAndRemovingCableChecksSleepingRadioImmediately(bool watcher)
    {
        var inventory = new Inventory(Cable, Radio);
        var radioReads = 0;
        bool awake = true;
        var brand = new TestBrand((device, _) =>
        {
            if (device.Link == LinkKind.Receiver)
            {
                radioReads++;
                if (!awake) return Task.FromResult(Observation.Fault(Failure.Disconnected, LinkState.Offline));
            }
            return Task.FromResult(Reading(device));
        });
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        await monitor.RefreshAsync();
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.True(monitor.TryMerge(Radio.Id, Cable.Id, new(ShowOnTaskbar: true)));
        await monitor.RefreshAsync();
        var tile = Assert.Single(TaskbarDevices.Select(monitor.Snapshot(), false));
        Assert.True(tile.Charging);
        Assert.Equal(64, tile.Percent);
        Assert.Equal(LinkKind.Cable, tile.Link);
        Assert.Equal("Mouse model", tile.Title);
        awake = false;
        await monitor.RefreshAsync(true);
        Assert.Equal(64, Assert.Single(monitor.Snapshot()).Percent);
        int before = radioReads;
        inventory.Items = [Radio];
        if (watcher)
        {
            inventory.Remove(new(Cable.BusId));
            Assert.Empty(TaskbarDevices.Select(monitor.Snapshot(), false));
        }
        awake = true;
        await monitor.RefreshAsync();
        Assert.Equal(before + 1, radioReads);
        tile = Assert.Single(TaskbarDevices.Select(monitor.Snapshot(), false));
        Assert.False(tile.Charging);
        Assert.Equal(59, tile.Percent);
        Assert.Equal(LinkKind.Receiver, tile.Link);
        Assert.Equal("Mouse model", tile.Title);
        inventory.Items = [];
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Empty(TaskbarDevices.Select(monitor.Snapshot(), false));
    }

    [Fact]
    public async Task CatalogueMatchCanBeBoundAfterABusyFirstReadWithNoHistory()
    {
        var busy = new TestBrand((_, _) => Task.FromResult(Observation.Fault(Failure.Busy)));
        await using var first = new DeviceMonitor(new Inventory(Cable), [busy], new(), clock);
        await first.RefreshAsync();
        Assert.Empty(first.Settings.Last);
        await using var second = new DeviceMonitor(new Inventory(Radio), [busy], first.Settings, clock);
        await second.RefreshAsync();
        Assert.Equal(Cable.Id, Assert.Single(second.RememberedConnections()).Id);
        Assert.True(second.TryMerge(Radio.Id, Cable.Id));
        Assert.True(Assert.Single(second.Snapshot()).CanSplit);
        Assert.Empty(second.RememberedConnections());
        Assert.Null(Assert.Single(second.Snapshot()).Percent);
    }

    [Fact]
    public async Task PreviousChildIsNotOfferedAfterReceiverRePairing()
    {
        var old = Radio.Key with { Child = new string('A', 32) };
        var fresh = Radio.Key with { Child = new string('B', 32) };
        var prefs = new Preferences();
        prefs.Bindings[Radio.Id] = fresh.Child!;
        foreach (var key in new[] { old.Id, Radio.Id, fresh.Id, "not-a-key" })
            prefs.Last[key] = [new(clock.Cell(20), clock.GetUtcNow())];
        await using var monitor = new DeviceMonitor(new Inventory(Cable), [], prefs, clock);
        await monitor.RefreshAsync();
        Assert.Equal(fresh.Id, Assert.Single(monitor.RememberedConnections()).Id);
        Assert.False(monitor.TryMerge(old.Id, Cable.Id, new("Do not save")));
        Assert.Empty(monitor.Settings.Groups);
        Assert.Empty(monitor.Settings.Devices);
        Assert.False(monitor.TryMerge(fresh.Id, Cable.Id, new(Low: 0)));
        Assert.False(monitor.TryMerge(fresh.Id, "unknown"));
        Assert.True(monitor.TryMerge(fresh.Id, Cable.Id));
        Assert.DoesNotContain(old.Id, monitor.Settings.Groups.Keys);
    }

    [Fact]
    public async Task SameModelHasNoAutomaticBindingAndSavedReadingsNeverBecomeLive()
    {
        var other = Cable with { Key = new("another", LinkKind.Cable) };
        var prefs = new Preferences();
        prefs.Last[Cable.Id] = [new(clock.Cell(100, charge: ChargeState.Charging), clock.GetUtcNow())];
        prefs.Last[Radio.Id] = [new(clock.Cell(82), clock.GetUtcNow())];
        await using var monitor = new DeviceMonitor(new Inventory(other), [], prefs, clock);
        await monitor.RefreshAsync();
        var live = Assert.Single(monitor.Snapshot());
        Assert.Null(live.Percent);
        Assert.False(live.CanSplit);
        var rows = monitor.RememberedConnections();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, item => Assert.Null(item.ConfirmedBattery));
        Assert.False(monitor.TryMerge(Radio.Id, Cable.Id));
        Assert.Empty(monitor.Settings.Groups);
    }

    [Theory]
    [InlineData("x.2.1.-")]
    [InlineData("x.5.-.-")]
    [InlineData("x.2.1.012345678901234567890123456789AB")]
    public void RestoresOnlyCanonicalKeys(string id)
    {
        Assert.True(ChannelKey.TryParse(id, out var key));
        Assert.Equal(id, key.Id);
        foreach (var input in new[] { "", ".", "device", "x.2.01.-", "x.3.1.-", "x.6.-.-", "x.2.-.abc", "x.1.-.-.y" })
            Assert.False(ChannelKey.TryParse(input, out _));
    }
}
