using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ClockCorrectionTests
{
    private readonly Clock time = new();
    private static readonly Endpoint Mouse = new(new("test", LinkKind.Receiver), "fixture", DeviceKind.Mouse, LinkState.Unknown);

    [Fact]
    public async Task ClockRollbackDoesNotSuppressTheNextScheduledRead()
    {
        int reads = 0;
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(time.Cell(++reads == 1 ? 12 : 49))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [adapter], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(12, Assert.Single(monitor.Snapshot()).Percent);
        time.AdjustClock(-120);
        var sink = new Notifications();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        time.Advance(3);
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
        Assert.Equal(49, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task ClockJumpCannotBypassIdleBackoffOrThePanelCooldown()
    {
        int reads = 0;
        var adapter = new TestBrand((_, _) =>
        {
            reads++;
            return Task.FromResult(Observation.Fault(Failure.Disconnected, LinkState.Offline));
        });
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [adapter], new(), time);
        await monitor.RefreshAsync();
        time.AdjustClock(120);
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        Assert.False(monitor.RequestVisibleLinkChecks());
        time.AdjustClock(-240);
        time.Advance();
        Assert.True(monitor.RequestVisibleLinkChecks());
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task ClockRollbackCannotRearmExpiredLowBatteryEvidence()
    {
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(time.Cell(9))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [adapter], new(), time);
        await monitor.RefreshAsync();
        time.Advance(12);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        time.AdjustClock(-8);
        var sink = new Notifications();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        await monitor.RefreshAsync();
        Assert.Equal(9, Assert.Single(monitor.Snapshot()).Percent);
        monitor.ReviewReminders(sink);
        Assert.Equal(AlertSeverity.Critical, Assert.Single(sink.Sent).Severity);
    }

    [Fact]
    public async Task ForwardJumpThenCorrectionCannotRearmAnExpiredLowReadingOrReminder()
    {
        int reads = 0;
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(time.Cell(++reads == 1 ? 7 : 55))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [adapter], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(7, Assert.Single(monitor.Snapshot()).Percent);
        time.AdjustClock(20);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        time.AdjustClock(-20);
        var sink = new Notifications();
        var review = monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        Assert.Null(Assert.Single(review.Cards).Percent);
        Assert.Equal(1, reads);
        time.Advance(3);
        await monitor.RefreshAsync();
        Assert.Equal(55, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public void OnlyTheExpiredHeadsetPartWaitsForNewEvidenceAfterClockCorrection()
    {
        var headset = new Endpoint(new("parts", LinkKind.BluetoothLE), "fixture", DeviceKind.Headset, LinkState.Online);
        var readings = new Telemetry(time: time);
        ChannelView Current() => readings.View(headset, false, time.GetUtcNow());
        var left = time.Cell(8, "left", source: Origin.Gatt);
        readings.Apply(Observation.Report(left, time.Cell(83, "right", source: Origin.Gatt)), time.GetUtcNow());
        time.Advance(8);
        readings.Apply(Observation.Report(time.Cell(79, "right", source: Origin.Gatt)), time.GetUtcNow());
        Assert.Equal(8, Current().Percent);
        time.AdjustClock(4);
        Assert.Equal("right", Assert.Single(Current().Current).Value.Part);
        time.AdjustClock(-4);
        Assert.Equal(79, Current().Percent);
        Assert.Equal(2, Current().Last.Count);
        time.AdvanceSeconds(1);
        readings.Apply(Observation.Report(time.Cell(9, "left", source: Origin.Gatt)), time.GetUtcNow());
        Assert.Equal(2, Current().Current.Count);
        Assert.Equal(9, Current().Percent);
    }

    [Fact]
    public async Task RepeatingTheSameSystemValueAfterAnExpiredSnapshotDoesNotRestoreIt()
    {
        var peer = Mouse with { Key = new("cached", LinkKind.Bluetooth), Connection = LinkState.Online, SystemPercent = 25 };
        var inventory = new Inventory(peer);
        await using var monitor = new DeviceMonitor(inventory, [new Adapters.BluetoothAdapter(time)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(25, Assert.Single(monitor.Snapshot()).Percent);
        time.AdjustClock(20);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        time.AdjustClock(-20);
        await monitor.RefreshAsync(true);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [peer with { SystemPercent = 24 }];
        time.AdvanceSeconds(1);
        await monitor.RefreshAsync();
        Assert.Equal(24, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task AnUnchangedSystemLevelCannotRenewAfterRollbackAndReconnection()
    {
        var peer = Mouse with { Key = new("peer", LinkKind.Bluetooth), Connection = LinkState.Online, SystemPercent = 52 };
        var inventory = new Inventory(peer);
        await using var monitor = new DeviceMonitor(inventory, [new Adapters.BluetoothAdapter(time)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(52, Assert.Single(monitor.Snapshot()).Percent);
        time.Advance(12);
        inventory.Remove(new DeviceRemoval(peer.BusId));
        time.AdjustClock(-9);
        await monitor.RefreshAsync(true);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [peer with { SystemPercent = 51 }];
        await monitor.RefreshAsync();
        Assert.Equal(51, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public void ANewDirectReportReplacesFutureDataButAReplayedReadingStillLoses()
    {
        var saved = time.Cell(27);
        var state = new Telemetry([new(saved, time.GetUtcNow())]);
        time.AdjustClock(-60);
        Assert.True(state.Apply(Observation.Report(time.Cell(54)), time.GetUtcNow()));
        var original = time.Cell(3);
        time.Advance();
        Assert.True(state.Apply(Observation.Report(time.Cell(45)), time.GetUtcNow()));
        Assert.False(state.Apply(Observation.Report(original), time.GetUtcNow()));
        Assert.Equal(45, state.View(Mouse, false, time.GetUtcNow()).Percent);
    }

    [Fact]
    public void AClockChangeIsNotIndependentConfirmationOfZero()
    {
        var state = new Telemetry();
        state.Apply(Observation.Report(time.Cell(74)), time.GetUtcNow());
        time.Advance();
        Assert.False(state.Apply(Observation.Report(time.Cell(0)), time.GetUtcNow()));
        time.AdjustClock(-60);
        Assert.False(state.Apply(Observation.Report(time.Cell(0)), time.GetUtcNow()));
        Assert.Null(state.View(Mouse, false, time.GetUtcNow()).Percent);
        time.Advance();
        Assert.True(state.Apply(Observation.Report(time.Cell(0)), time.GetUtcNow()));
        Assert.Equal(0, state.View(Mouse, false, time.GetUtcNow()).Percent);
    }

    [Fact]
    public void RepeatedSystemPropertyCannotGetANewTimestampWhenTheClockMovesBack()
    {
        var state = new Telemetry();
        var cached = time.Cell(14, source: Origin.Windows);
        state.Apply(Observation.Report(cached), time.GetUtcNow());
        time.AdjustClock(-60);
        Assert.False(state.Apply(Observation.Report(time.Cell(14, source: Origin.Windows)), time.GetUtcNow()));
        Assert.Null(state.View(Mouse, false, time.GetUtcNow()).Percent);
        Assert.True(state.Apply(Observation.Report(time.Cell(15, source: Origin.Windows)), time.GetUtcNow()));
        Assert.Equal(15, state.View(Mouse, false, time.GetUtcNow()).Percent);
    }
}
