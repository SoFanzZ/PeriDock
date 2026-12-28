using PeriDock.Application;
using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class AdaptiveMonitoringTests
{
    [Fact]
    public void ARepeatedPartCannotEvictAnEarlierWithdrawalFromTheProvisionalBuffer()
    {
        var clock = new Clock();
        var buffer = new NotificationBuffer(3);
        var leftOut = new Observation(LinkState.Online, []) { Absent = [new("L", clock.GetUtcNow())] };
        buffer.Add(leftOut);
        var first = clock.Cell(90, "R", source: Origin.Gatt);
        for (int i = 0; i < 600; i++)
            buffer.Add(Observation.Report(first with { ReadAt = first.ReadAt.AddTicks(i) }));
        var state = new BatteryStatusUpdate("R", first.ReadAt, ChargeState.Charging, PowerSource.External);
        for (int i = 0; i < 600; i++)
            buffer.Add(new Observation(LinkState.Online, []) { Status = state with { } });
        Assert.Equal(3, buffer.Items.Count);
        Assert.Same(leftOut, buffer.Items.Peek());
        buffer.Add(Observation.Report(first with { SampledAt = first.SampledAt!.Value.AddTicks(1),
            ReadAt = first.ReadAt.AddTicks(1) }));
        Assert.Equal(3, buffer.Items.Count);
        Assert.DoesNotContain(leftOut, buffer.Items);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedeliveryOfTheSameSampleDoesNotWriteOrReschedule(bool laterReceipt)
    {
        var clock = new Clock();
        var sample = clock.Cell(73, source: Origin.Gatt);
        var adapter = new Notifying(clock) { OverrideRead = Observation.Report(sample) };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        int saves = 0, publishes = 0;
        monitor.SaveRequested += _ => saves++;
        monitor.Changed += () => publishes++;
        clock.Advance(7);
        var repeated = Observation.Report(laterReceipt ? sample with { ReadAt = clock.GetUtcNow() } : sample);
        for (int i = 0; i < 1000; i++) adapter.Push!(repeated);
        Assert.Equal(0, saves);
        Assert.Equal(0, publishes);
        Assert.Equal(sample, Assert.Single(monitor.Snapshot()).ConfirmedBattery);
        clock.Advance();
        Assert.True(monitor.HasDueReads());
        clock.Advance(3);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        adapter.Push!(Observation.Report(clock.Cell(73, source: Origin.Gatt)));
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(1, saves);
        Assert.Equal(1, publishes);
    }

    [Fact]
    public async Task ARedeliveredGaugeCannotSupersedeTheConcurrentPoll()
    {
        var clock = new Clock();
        var sample = clock.Cell(73, source: Origin.Gatt);
        var adapter = new Notifying(clock) { OverrideRead = Observation.Report(sample) };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        adapter.DuringRead = () => adapter.Push!(Observation.Report(sample));
        adapter.OverrideRead = Observation.Report(clock.Cell(61, source: Origin.Gatt));
        await monitor.RefreshAsync(true);
        Assert.Equal(61, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task AStatusDuplicateDoesNotRedrawButNewPowerAtTheSameTimestampStillApplies()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock)
        {
            OverrideRead = Observation.Report(clock.Cell(55, source: Origin.Gatt))
        };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        int publishes = 0;
        monitor.Changed += () => publishes++;
        clock.Advance();
        var state = new BatteryStatusUpdate(Cell.Main, clock.GetUtcNow(), ChargeState.Charging, PowerSource.External);
        var update = new Observation(LinkState.Online, []) { Status = state };
        for (int i = 0; i < 100; i++) adapter.Push!(update);
        Assert.Equal(1, publishes);
        Assert.Equal(ChargeState.Charging, Assert.Single(monitor.Snapshot()).ConfirmedBattery?.Charge);
        adapter.Push!(update with { Status = state with { Charge = ChargeState.Discharging, Power = PowerSource.Battery } });
        Assert.Equal(2, publishes);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.True(monitor.HasDueReads());
    }

    [Fact]
    public void FirstReadingOfANewSessionAndChangedMeasurementAreNotDuplicates()
    {
        var clock = new Clock();
        var at = clock.GetUtcNow();
        var sample = clock.Cell(15, source: Origin.Gatt);
        var data = new Telemetry(time: clock);
        var update = Observation.Report(sample);
        Assert.True(data.Apply(update, at));
        Assert.True(data.SupersededNotification(update, at));
        Assert.False(data.SupersededNotification(Observation.Report(sample with { Percent = 9 }), at));
        Assert.False(data.SupersededNotification(Observation.Report(sample with { Charge = ChargeState.Charging }), at));
        Assert.False(data.SupersededNotification(Observation.Report(sample with { Part = "other" }), at));
        data.Invalidate(LinkState.Offline, Failure.Disconnected);
        Assert.False(data.SupersededNotification(update, at));
    }
}
