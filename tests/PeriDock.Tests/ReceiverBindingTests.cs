using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReceiverBindingTests
{
    private static readonly Endpoint Receiver = HidReplay.At(0x046d, 0xc548);
    private static readonly Endpoint Cable = new(new("cabled", LinkKind.Cable), "Mouse", DeviceKind.Mouse, LinkState.Online);
    private static readonly string Owner = new('a', 32);
    private readonly Clock clock = new();

    private TestBrand Adapter(Func<string> child) => new((e, _) => Task.FromResult(
        e.Link == LinkKind.Cable ? Observation.Report(clock.Cell(81)) :
            Observation.Report(clock.Cell(73)) with { BindingToken = child(), ReportedKind = DeviceKind.Mouse }));

    [Fact]
    public async Task PlaceholderCannotBindInEitherDirectionOrBecomeAnOfflineCandidateAfterSavingOptions()
    {
        var prefs = new Preferences();
        await using (var monitor = new DeviceMonitor(new Inventory(Receiver, Cable), [], prefs, clock))
        {
            await monitor.RefreshAsync();
            var slot = monitor.Snapshot().Single(c => c.Id == Receiver.Id);
            Assert.True(slot.NeedsReceiverIdentity);
            Assert.Empty(DeviceAssociations.RankCandidates(slot, monitor.Snapshot()));
            Assert.Empty(DeviceAssociations.RankCandidates(monitor.Snapshot().Single(c => c.Id == Cable.Id), monitor.Snapshot()));
            Assert.False(monitor.TryMerge(Receiver.Id, Cable.Id));
            Assert.False(monitor.TryMerge(Cable.Id, Receiver.Id));
            Assert.Empty(monitor.Settings.Groups);
            monitor.Configure(Receiver.Id, new("临时接收器"));
            prefs = monitor.Settings;
        }
        await using var restarted = new DeviceMonitor(new Inventory(Cable), [], prefs, clock);
        await restarted.RefreshAsync();
        Assert.DoesNotContain(restarted.RememberedConnections(), c => c.Id == Receiver.Id);
        Assert.False(restarted.TryMerge(Cable.Id, Receiver.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VerifiedOwnerCanBindOfflineAndReplacementDoesNotInheritSharedOptions(bool cablePrimary)
    {
        var prefs = new Preferences();
        string token = Owner;
        var original = new DeviceSettings("Work", Low: 35, ShowOnTaskbar: true);
        string id;
        await using (var monitor = new DeviceMonitor(new Inventory(Receiver, Cable), [Adapter(() => token)], prefs, clock))
        {
            await monitor.RefreshAsync(true);
            monitor.Configure(Cable.Id, original);
            Assert.NotNull(monitor.SetReceiverSlot(Receiver.Id, 1, true));
            await monitor.RefreshAsync(true);
            var identified = monitor.Snapshot().Single(c => c.Device.Link == LinkKind.Receiver);
            Assert.Equal(73, identified.Percent);
            Assert.True(identified.AllowsBinding);
            id = identified.Id;
            Assert.NotEqual(Receiver.Id, id);
            prefs = monitor.Settings;
        }
        var inventory = new Inventory(Cable);
        await using var m = new DeviceMonitor(inventory, [Adapter(() => token)], prefs, clock);
        await m.RefreshAsync(true);
        var remembered = Assert.Single(m.RememberedConnections());
        Assert.Equal(id, remembered.Id);
        Assert.Null(remembered.Percent);
        Assert.True(m.TryMerge(cablePrimary ? Cable.Id : id, cablePrimary ? id : Cable.Id, original));
        inventory.Items = [Receiver];
        await m.RefreshAsync(true);
        Assert.NotNull(m.SetReceiverSlot(id, 1, true));
        await m.RefreshAsync(true);
        var card = Assert.Single(m.Snapshot());
        Assert.Equal(original, card.Options);
        Assert.Equal(73, card.Percent);
        Assert.Equal(2, card.BoundConnections.Count);
        token = new('b', 32);
        await m.RefreshAsync(true);
        var fresh = m.Snapshot().Single(c => c.Device.Key.Child == token);
        Assert.False(fresh.CanSplit);
        Assert.False(fresh.Active.PreviewEnabled);
        Assert.Null(fresh.Percent);
        Assert.Equal(new DeviceSettings(), fresh.Options);
        Assert.DoesNotContain(fresh.Id, m.Settings.Groups.Keys);
        Assert.Equal(original, m.Settings.For(cablePrimary ? Cable.Id : id));
    }

    [Fact]
    public async Task ExplicitRebindReplacesOnlyLegacyEmptyAddressAndSupportsUndo()
    {
        var prefs = new Preferences();
        prefs.Groups[Receiver.Id] = prefs.Groups[Cable.Id] = Cable.Id;
        prefs.Devices[Cable.Id] = new("Work", Low: 35);
        await using var monitor = new DeviceMonitor(new Inventory(Receiver, Cable), [Adapter(() => Owner)], prefs, clock);
        await monitor.RefreshAsync(true);
        Assert.NotNull(monitor.SetReceiverSlot(Receiver.Id, 1, true));
        await monitor.RefreshAsync(true);
        var id = monitor.Snapshot().Single(c => c.Device.Key.Child == Owner).Id;
        Assert.Equal(2, monitor.Snapshot().Count);
        Assert.True(monitor.TryMerge(Cable.Id, id));
        var recovered = Assert.Single(monitor.Snapshot());
        Assert.Equal(0, recovered.UndiscoveredChannels);
        Assert.Equal(2, recovered.BoundConnections.Count);
        Assert.Equal(35, recovered.Options.Low);
        Assert.True(monitor.TryUndoBinding(out _));
        Assert.Equal(Cable.Id, monitor.Settings.Groups[Receiver.Id]);
        Assert.False(monitor.Settings.Groups.ContainsKey(id));
    }
}
