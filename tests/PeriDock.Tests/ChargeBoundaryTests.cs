using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class AdaptiveMonitoringTests
{
    [Theory]
    [InlineData(ChargeState.Discharging)]
    [InlineData(ChargeState.NotCharging)]
    public async Task EqualTimestampUnplugDoesNotTurnAChargingGaugeIntoAnAlert(ChargeState unplug)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var at = clock.GetUtcNow();
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 7, at, ChargeState.Charging));
        await monitor.RefreshAsync();
        adapter.Push!(new Observation(LinkState.Online, []) { Status = new("L", at, unplug, PowerSource.Battery) });
        var awaiting = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Empty(sink.Sent);
        Assert.Null(awaiting.Percent);
        Assert.True(monitor.HasDueReads());
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 7, at)));
        Assert.Null(Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 9, clock.GetUtcNow())));
        Assert.Equal(9, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Equal(9, Assert.Single(sink.Sent).Percent);
    }

    [Theory]
    [InlineData(LinkState.Online)]
    [InlineData(LinkState.Unknown)]
    public async Task FailedPostChargePollDoesNotAllowLatePreChargeLevel(LinkState fault)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var at = clock.GetUtcNow();
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 7, at, ChargeState.Charging));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        var old = Component("L", BatteryPosition.Left, 8, clock.GetUtcNow());
        clock.AdvanceSeconds(1);
        adapter.Push!(new Observation(LinkState.Online, [])
            { Status = new("L", clock.GetUtcNow(), ChargeState.Discharging, PowerSource.Battery) });
        Assert.True(monitor.HasDueReads());
        clock.AdvanceSeconds(1);
        adapter.OverrideRead = Observation.Fault(Failure.Timeout, fault);
        await monitor.RefreshAsync();
        Assert.False(monitor.HasDueReads());
        adapter.Push!(Observation.Report(old with { ReadAt = clock.GetUtcNow() }));
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Empty(sink.Sent);
        Assert.Null(card.Percent);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 47, clock.GetUtcNow())));
        Assert.Equal(47, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public async Task EquallyTimedRemovalWinsOverUnplugEvenAfterAReadError()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 7, clock.GetUtcNow(), ChargeState.Charging));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        var t = clock.GetUtcNow();
        adapter.Push!(new Observation(LinkState.Online, [])
            { Status = new("L", t, ChargeState.Discharging, PowerSource.Battery) });
        Assert.True(monitor.HasDueReads());
        adapter.Push!(new Observation(LinkState.Online, []) { Absent = [new("L", t)] });
        Assert.False(monitor.HasDueReads());
        adapter.OverrideRead = Observation.Fault(Failure.Timeout);
        await monitor.RefreshAsync(force: true);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 8, t) with { ReadAt = clock.GetUtcNow() }));
        Assert.Null(Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 11, clock.GetUtcNow())));
        Assert.Equal(11, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Equal(11, Assert.Single(sink.Sent).Percent);
    }

    [Fact]
    public async Task NewSiblingSnapshotCannotResurrectAGaugeFromBeforeTheUnplug()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 7, clock.GetUtcNow(), ChargeState.Charging));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        var old = Component("L", BatteryPosition.Left, 8, clock.GetUtcNow());
        clock.AdvanceSeconds(1);
        adapter.Push!(new Observation(LinkState.Online, [])
            { Status = new("L", clock.GetUtcNow(), ChargeState.Discharging, PowerSource.Battery) });
        adapter.OverrideRead = Observation.Fault(Failure.Timeout);
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        var right = Component("R", BatteryPosition.Right, 61, clock.GetUtcNow());
        adapter.OverrideRead = new(LinkState.Online, [old, right], IsSnapshot: true);
        await monitor.RefreshAsync(force: true);
        adapter.Push!(Observation.Report(old with { ReadAt = clock.GetUtcNow() }));
        Assert.Equal(61, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 42, clock.GetUtcNow())));
        Assert.Equal(42, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
    }
}
