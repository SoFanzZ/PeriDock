using System.Text.Json;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

// Simulated protocol output exercised through discovery, admission, binding
// and snapshots. No physical device, user profile or keyboard input is used.
public sealed class PhysicalBindingTests
{
    private const string Unit = "5A2A5BB137AD03D020E793722D29356E";
    private const string Other = "E3DAB9E8A8B9DC52C264CD029D8FC59F";
    private const string Child = "41FFADF64796ACEC087D8400679CC7F4";
    private static readonly Endpoint Cable = HidReplay.At(0x046d, 0xc09b) with { Key = new("mouseCable", LinkKind.Cable) };
    private static readonly Endpoint Radio = HidReplay.At(0x046d, 0xc539) with { Key = new("mouseRadio", LinkKind.Receiver, 1) };
    private static readonly string ReceiverId = (Radio.Key with { Child = Child }).Id;
    private readonly Clock clock = new();
    private readonly List<bool> skipped = [];
    private string? cableUnit = Unit;
    private string token = Child;
    private DeviceKind kind = DeviceKind.Mouse;
    private int cableLevel = 84;

    private static Preferences Reload(Preferences preferences)
    {
        var directory = Directory.CreateTempSubdirectory("PeriDock-test-pair-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            store.Save(preferences);
            Assert.DoesNotContain(Unit, File.ReadAllText(store.FilePath), StringComparison.Ordinal);
            return store.Load().Value;
        }
        finally { directory.Delete(true); }
    }

    private DeviceMonitor Monitor(Inventory inventory, Preferences? settings = null) => new(inventory,
        [new TestBrand((d, _) =>
        {
            if (d.Link == LinkKind.Cable)
            {
                lock (skipped) skipped.Add(d.SkipPhysicalIdentityProbe);
                return Task.FromResult(Observation.Report(clock.Cell(cableLevel, charge: ChargeState.Charging)) with
                    { PhysicalIdentity = d.SkipPhysicalIdentityProbe ? null : cableUnit });
            }
            return Task.FromResult(Observation.Report(clock.Cell(64)) with
                { BindingToken = token, ReportedKind = kind, PhysicalIdentity = Unit });
        })], settings ?? new(), clock);

    private async Task Read(DeviceMonitor monitor)
    {
        await monitor.RefreshAsync();
        foreach (var c in monitor.Snapshot().SelectMany(card => card.Channels))
            if (c.Discovered && !c.PreviewEnabled) monitor.SetPreview(c.Device.Id, true);
        clock.Advance();
        await monitor.RefreshAsync(true);
    }

    [Fact]
    public async Task VerifiedHandoverKeepsProfileAndSeparateReadingsThenRespectsSplit()
    {
        var inventory = new Inventory(Radio);
        await using var monitor = Monitor(inventory);
        await Read(monitor);
        var wireless = Assert.Single(monitor.Snapshot());
        Assert.Equal(Unit, wireless.Device.PhysicalIdentity);
        Assert.Equal(64, wireless.Percent);
        monitor.Configure(wireless.Id, new("办公鼠标"));
        inventory.Items = [Cable];
        await Read(monitor);
        var shared = Assert.Single(monitor.Snapshot());
        Assert.Equal(ReceiverId, shared.Id);
        Assert.Equal("办公鼠标", shared.Title);
        Assert.Equal(LinkKind.Cable, shared.Device.Link);
        Assert.Equal(84, shared.Percent);
        Assert.Equal(2, shared.BoundConnections.Count);
        Assert.Equal(64, Assert.Single(monitor.Settings.Last[ReceiverId]).Value.Percent);
        Assert.DoesNotContain(Unit, JsonSerializer.Serialize(monitor.Settings), StringComparison.Ordinal);
        clock.Advance();
        await monitor.RefreshAsync(true);
        Assert.Equal([false, true], skipped);
        Assert.True(monitor.TrySplit(Assert.Single(monitor.Snapshot())));
        Assert.Contains(DeviceAssociations.SuggestionKey(Cable.Id, ReceiverId), monitor.Settings.DismissedAssociations);
        Assert.Null(monitor.Settings.KnownConnections[Cable.Id].PairProof);
        await using var restart = Monitor(new(Cable, Radio), Reload(monitor.Settings));
        await Read(restart);
        Assert.Equal(2, restart.Snapshot().Count);
        Assert.Empty(restart.Settings.Groups);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(Other)]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF")]
    [InlineData("invalid")]
    public async Task UnconfirmedOrDifferentUnitNeverJoinsAndMissingIdentityIsNotRepeated(string? value)
    {
        cableUnit = value;
        await using var monitor = Monitor(new(Cable, Radio));
        await Read(monitor);
        clock.Advance();
        await monitor.RefreshAsync(true);
        Assert.Equal([false, true], skipped);
        Assert.Empty(monitor.Settings.Groups);
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.All(monitor.Snapshot(), c => Assert.NotNull(c.Percent));
    }

    [Fact]
    public async Task RepeatedUnitOrConflictingKindOrSettingsNeverAutoJoin()
    {
        var third = Cable with { Key = new("anotherCable", LinkKind.Cable) };
        await using var duplicate = Monitor(new(Cable, Radio, third));
        await Read(duplicate);
        Assert.Equal(3, duplicate.Snapshot().Count);
        Assert.Empty(duplicate.Settings.Groups);
        kind = DeviceKind.Keyboard;
        await using var conflict = Monitor(new(Cable, Radio));
        await Read(conflict);
        Assert.Empty(conflict.Settings.Groups);
        kind = DeviceKind.Mouse;
        var settings = new Preferences();
        settings.Devices[Cable.Id] = new("单独的有线设置");
        await using var customised = Monitor(new(Cable, Radio), settings);
        await Read(customised);
        Assert.Empty(customised.Settings.Groups);
        Assert.Equal("单独的有线设置", customised.Settings.For(Cable.Id).Alias);
    }

    [Fact]
    public async Task CableReplacedOrReceiverRepairedDoesNotShareThePreviousProfile()
    {
        await using var first = Monitor(new(Cable, Radio));
        await Read(first);
        var card = Assert.Single(first.Snapshot());
        first.Configure(card.Id, new("原来的鼠标"));
        var saved = Reload(first.Settings);
        Assert.NotNull(saved.KnownConnections[Cable.Id].PairProof);
        await using var returned = Monitor(new(Cable), saved);
        await Read(returned);
        Assert.Equal("原来的鼠标", Assert.Single(returned.Snapshot()).Title);
        cableUnit = Other;
        await using var swapped = Monitor(new(Cable), saved);
        await Read(swapped);
        Assert.Empty(swapped.Settings.Groups);
        Assert.NotEqual("原来的鼠标", Assert.Single(swapped.Snapshot()).Title);
        token = Other;
        await using var repaired = Monitor(new(Radio), saved);
        await Read(repaired);
        var newOwner = Assert.Single(repaired.Snapshot());
        Assert.NotEqual(ReceiverId, newOwner.Id);
        Assert.NotEqual("原来的鼠标", newOwner.Title);
        Assert.Null(newOwner.Percent);
    }

    [Fact]
    public async Task ARealTransitionExpiresOnMonotonicTimeAndInitialInventoryIsQuiet()
    {
        var inventory = new Inventory(Cable);
        await using var monitor = new DeviceMonitor(inventory, [], new(), clock);
        await monitor.RefreshAsync();
        Assert.False(Assert.Single(monitor.Snapshot()).Device.RecentTransition);
        inventory.Items = [Radio];
        await monitor.RefreshAsync();
        Assert.All(monitor.Snapshot(), c => Assert.True(c.Device.RecentTransition));
        clock.AdjustClock(-300);
        clock.AdvanceSeconds(91);
        Assert.All(monitor.Snapshot(), c => Assert.False(c.Device.RecentTransition));
    }

    [Fact]
    public async Task AlertOriginSurvivesAutomaticJoinAndSystemFallbackAtTheSamePort()
    {
        cableLevel = 9;
        var settings = new Preferences();
        settings.Alerts[Cable.Id + "/" + Cell.Main] = AlertSeverity.Critical;
        await using var first = Monitor(new(Cable, Radio), settings);
        await Read(first);
        var card = Assert.Single(first.Snapshot());
        first.Configure(card.Id, new("旧配置"));
        var joined = first.Settings;
        Assert.Equal(AlertSeverity.Critical, joined.Alerts[ReceiverId + "/" + Cell.Main]);
        Assert.Equal(AlertSeverity.Critical, joined.BoundAlerts[Cable.Id + "/" + Cell.Main]);
        var replacement = Cable with { BatteryProtocol = null, PreviewProtocol = false, SystemPercent = 51 };
        await using var returned = new DeviceMonitor(new Inventory(replacement), [], joined, clock);
        await returned.RefreshAsync();
        Assert.Empty(returned.Settings.Groups);
        Assert.Empty(returned.Settings.BoundAlerts);
        Assert.Equal(AlertSeverity.Critical, returned.Settings.Alerts[Cable.Id + "/" + Cell.Main]);
        Assert.NotEqual("旧配置", Assert.Single(returned.Snapshot()).Title);
    }

    [Fact]
    public async Task OnlyVerifiedReportsSupplyAnIdentityAndTheWatcherGapRetiresIt()
    {
        var spoof = Cable with { PhysicalIdentity = Other, RecentTransition = true, SkipPhysicalIdentityProbe = true };
        await using var monitor = Monitor(new(spoof));
        await monitor.RefreshAsync();
        var initial = Assert.Single(monitor.Snapshot()).Device;
        Assert.Null(initial.PhysicalIdentity);
        Assert.False(initial.RecentTransition);
        await Read(monitor);
        Assert.Equal(Unit, Assert.Single(monitor.Snapshot()).Device.PhysicalIdentity);
        monitor.RevokePreviews();
        Assert.Null(Assert.Single(monitor.Snapshot()).Device.PhysicalIdentity);
        await Read(monitor);
        monitor.Suspend();
        Assert.Null(Assert.Single(monitor.Snapshot()).Device.PhysicalIdentity);
    }

    [Fact]
    public async Task DuplicateArrivingAfterThePairWasConfirmedReleasesOnlyAutomaticMembership()
    {
        var inventory = new Inventory(Cable, Radio);
        await using var monitor = Monitor(inventory);
        await Read(monitor);
        Assert.Single(monitor.Snapshot());
        inventory.Items = [Cable, Radio, Cable with { Key = new("duplicate", LinkKind.Cable) }];
        await Read(monitor);
        Assert.Empty(monitor.Settings.Groups);
        Assert.Equal(3, monitor.Snapshot().Count);
        Assert.True(monitor.TryMerge(ReceiverId, Cable.Id));
        await Read(monitor);
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.Null(monitor.Settings.KnownConnections[Cable.Id].PairProof);
    }

    [Fact]
    public async Task SavedBluetoothAndWiredGroupCanReviewDongleWithoutBorrowingBluetoothLevel()
    {
        var bt = new Endpoint(new("bt", LinkKind.BluetoothLE), "Node 75 LP-1", DeviceKind.Keyboard, LinkState.Online);
        var cable = new Endpoint(new("keyboard", LinkKind.Cable), "USB", DeviceKind.Keyboard, LinkState.Unknown,
            Vendor.NuPhy, Label: "NuPhy Node 75 LP") { UsbMatch = UsbMatch.IdentificationOnly };
        var dongle = HidCatalog.Classify(new(new("dongle", LinkKind.Usb), "Node 75 LP Dongle", DeviceKind.Other,
            LinkState.Unknown, Interfaces: [new("u1", 0x19f5, 0x2620, 0x0043, 3, 1, 0, 65, 65, 0)]));
        await using var previous = new DeviceMonitor(new Inventory(bt, cable), [new TestBrand((_, _) =>
            Task.FromResult(Observation.Report(clock.Cell(91, source: Origin.Gatt))))], new(), clock);
        await previous.RefreshAsync();
        previous.Configure(bt.Id, new("主键盘"));
        Assert.True(previous.TryMerge(bt.Id, cable.Id));
        var saved = Reload(previous.Settings);
        Assert.Equal("NuPhy Node 75 LP", saved.KnownConnections[bt.Id].BluetoothModel);
        Assert.DoesNotContain("Node 75 LP-1", JsonSerializer.Serialize(saved), StringComparison.Ordinal);
        await using var now = new DeviceMonitor(new Inventory(dongle), [], saved, clock);
        await now.RefreshAsync();
        var old = Assert.Single(now.RememberedConnections());
        var peer = Assert.Single(now.Snapshot());
        Assert.All(old.Channels, c => Assert.False(c.Discovered));
        Assert.Equal(peer, DeviceAssociations.Suggest(old, [old, peer]));
        Assert.True(now.TryMerge(new ConnectionBinding(old, peer, old.Options, RequireSuggestion: true)));
        var joined = Assert.Single(now.Snapshot());
        Assert.Equal(3, joined.BoundConnections.Count);
        Assert.Equal("主键盘", joined.Title);
        Assert.Null(joined.Percent);
        Assert.True(now.TryDetach(joined, peer.Id));
        Assert.False(now.TryMerge(old.Id, peer.Id, requireSuggestion: true));
        await using var dismissed = new DeviceMonitor(new Inventory(dongle), [], saved, clock);
        await dismissed.RefreshAsync();
        Assert.True(dismissed.DismissAssociation(old.Id, peer.Id));
        Assert.False(dismissed.TryMerge(old.Id, peer.Id, requireSuggestion: true));
        Assert.True(dismissed.TryMerge(old.Id, peer.Id));
    }
}
