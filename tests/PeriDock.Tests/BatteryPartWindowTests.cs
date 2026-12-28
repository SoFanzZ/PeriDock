using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BatteryPartWindowTests
{
    private static readonly Endpoint Headset = new(new("buds", LinkKind.BluetoothLE), "Headset",
        DeviceKind.Headset, LinkState.Online);
    private readonly Clock clock = new();

    private Observation Snapshot(string name, int count = Observation.MaxParts) =>
        Observation.Report(Enumerable.Range(0, count).Select(i =>
            clock.Cell(40 + i, name + i, source: Origin.Gatt)).ToArray()) with { IsSnapshot = true };

    [Fact]
    public void WindowsCacheDoesNotConsumeARealBatterySlotForever()
    {
        var data = new Telemetry(time: clock);
        Assert.True(data.Apply(Observation.Report(clock.Cell(83, source: Origin.Windows)), clock.GetUtcNow()));
        var before = data.Last;
        clock.Advance();
        Assert.True(data.Apply(Snapshot("bas-"), clock.GetUtcNow()));
        Assert.Equal(Observation.MaxParts, data.Last.Count);
        Assert.Equal(Observation.MaxParts, data.View(Headset, false, clock.GetUtcNow()).Current.Count);
        Assert.All(data.Last, row => Assert.Equal(83, row.SupersededWindowsPercent));
        Assert.Equal(83, Assert.Single(before).Value.Percent);
        var restored = new Telemetry(data.Last, clock);
        clock.Advance();
        Assert.True(restored.Apply(Snapshot("bas-"), clock.GetUtcNow()));
        Assert.Equal(Observation.MaxParts, restored.View(Headset, false, clock.GetUtcNow()).Current.Count);
    }

    [Fact]
    public void CompleteNewServiceMapsCanRotateWithoutLeakingTheOldReadings()
    {
        var data = new Telemetry(time: clock);
        var first = Snapshot("orig-");
        Assert.True(data.Apply(first, clock.GetUtcNow()));
        var original = data.Last;
        for (int cycle = 0; cycle < 40; cycle++)
        {
            clock.Advance();
            string prefix = $"set-{cycle}-";
            Assert.True(data.Apply(Snapshot(prefix), clock.GetUtcNow()));
            Assert.Equal(Observation.MaxParts, data.Last.Count);
            var view = data.View(Headset, false, clock.GetUtcNow());
            Assert.Equal(Failure.None, view.Error);
            Assert.Equal(Observation.MaxParts, view.Current.Count);
            Assert.All(view.Current, row => Assert.StartsWith(prefix, row.Value.Part));
            Assert.True(data.SupersededNotification(Observation.Report(first.Cells[0]), clock.GetUtcNow()));
        }
        Assert.All(original, row => Assert.StartsWith("orig-", row.Value.Part));
    }

    private Observation Withdraw(string prefix, int count, bool complete) =>
        new(LinkState.Online, [], IsSnapshot: complete)
        {
            Absent = Enumerable.Range(0, count)
                .Select(i => new AbsentBattery(prefix + i, clock.GetUtcNow())).ToArray()
        };

    [Fact]
    public void ReplacementWithdrawalMapStillRemovesEveryNewBattery()
    {
        var data = new Telemetry(time: clock);
        data.Apply(Withdraw("old-", Observation.MaxParts, true), clock.GetUtcNow());
        clock.Advance();
        var active = Snapshot("live-");
        Assert.True(data.Apply(active, clock.GetUtcNow()));
        clock.Advance();
        data.Apply(Withdraw("live-", Observation.MaxParts, true), clock.GetUtcNow());
        var view = data.View(Headset, false, clock.GetUtcNow());
        Assert.Equal(Failure.Unavailable, view.Error);
        Assert.Empty(view.Current);
        Assert.Equal(Observation.MaxParts, data.Last.Count);
        Assert.True(data.SupersededNotification(Observation.Report(active.Cells[^1]), clock.GetUtcNow()));
        clock.Advance();
        Assert.True(data.Apply(Snapshot("next-"), clock.GetUtcNow()));
        Assert.Equal(Observation.MaxParts, data.View(Headset, false, clock.GetUtcNow()).Current.Count);
    }

    [Fact]
    public void AnOverflowingIncrementCannotSilentlyLeaveTheRemovedReadingVisible()
    {
        var data = new Telemetry(time: clock);
        var live = clock.Cell(9, "live-0", source: Origin.Gatt);
        data.Apply(Observation.Report(live), clock.GetUtcNow());
        clock.Advance();
        data.Apply(Withdraw("old-", Observation.MaxParts, false), clock.GetUtcNow());
        Assert.Equal(9, data.View(Headset, false, clock.GetUtcNow()).Percent);
        clock.Advance();
        data.Apply(Withdraw("live-", 1, false), clock.GetUtcNow());
        var blocked = data.View(Headset, false, clock.GetUtcNow());
        Assert.Equal(Failure.InvalidReport, blocked.Error);
        Assert.Empty(blocked.Current);
        clock.Advance();
        data.Apply(Withdraw("live-", 1, true), clock.GetUtcNow());
        Assert.Equal(Failure.Unavailable, data.View(Headset, false, clock.GetUtcNow()).Error);
        Assert.True(data.SupersededNotification(Observation.Report(live), clock.GetUtcNow()));
    }

    [Fact]
    public void OnlyExplicitNewerServiceSnapshotsCanMakeRoom()
    {
        var data = new Telemetry(time: clock);
        var late = Snapshot("late-");
        clock.Advance();
        Assert.True(data.Apply(Snapshot("live-"), clock.GetUtcNow()));
        var before = data.Last;
        clock.Advance();
        foreach (var bad in new[] { late, Snapshot("increment-", 1) with { IsSnapshot = false },
            Snapshot("unsupported-") with { Cells = [clock.Cell(73)] },
            Snapshot("over-", Observation.MaxParts + 1) })
        {
            Assert.False(data.Apply(bad, clock.GetUtcNow()));
            Assert.Equal(Failure.InvalidReport, data.View(Headset, false, clock.GetUtcNow()).Error);
            Assert.Same(before, data.Last);
        }
        Assert.True(data.Apply(Snapshot("new-", 2), clock.GetUtcNow()));
        Assert.Equal(Observation.MaxParts, data.Last.Count);
        Assert.Equal(2, data.View(Headset, false, clock.GetUtcNow()).Current.Count);
        Assert.Equal(30, data.Last.Count(s => s.Value.Part.StartsWith("live-", StringComparison.Ordinal)));
    }
}
