using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class EvidenceTests
{
    private static readonly Endpoint Radio = new(new("receiver", LinkKind.Receiver, 1),
        "fixture", DeviceKind.Mouse, LinkState.Unknown);
    private readonly Clock time = new();

    [Fact]
    public void RepeatedViewsShareImmutableEvidenceButAlwaysReevaluateFreshness()
    {
        var samples = new Telemetry(time: time);
        ChannelView Read(bool paused = false) => samples.View(Radio, paused, time.GetUtcNow());
        samples.Apply(Observation.Report(time.Cell(65)), time.GetUtcNow());
        var first = Read();
        Assert.Same(first.Last, Read().Last);
        Assert.Same(first.Last, first.Current);
        Assert.Throws<NotSupportedException>(() => ((IList<RecordedCell>)first.Current).Clear());
        Assert.Empty(Read(true).Current);
        Assert.Equal(65, Read().Percent);
        time.Advance(11);
        Assert.True(Read().Stale);
        Assert.Empty(Read().Current);
        Assert.Same(first.Last, Read().Last);
        samples.Apply(Observation.Report(time.Cell(55)), time.GetUtcNow());
        Assert.Equal(55, Read().Percent);
        Assert.NotSame(first.Last, Read().Last);
        Assert.Equal(65, first.Percent);
        samples.Invalidate(LinkState.Offline, Failure.Disconnected);
        Assert.Empty(Read().Current);
    }

    [Fact]
    public void PartialSnapshotCanExcludeAnyCombinationOfEarlierCells()
    {
        var samples = new Telemetry(time: time);
        string[] parts = ["left", "right", "case"];
        void Publish(int mask)
        {
            time.Advance();
            var values = parts.Where((_, i) => (mask & (1 << i)) != 0)
                .Select(p => time.Cell(65, p, source: Origin.Gatt)).ToArray();
            samples.Apply(Observation.Report(values) with { IsSnapshot = true }, time.GetUtcNow());
        }
        Publish(7);
        var baseline = samples.Last;
        for (int mask = 1; mask <= 7; mask++)
        {
            Publish(mask);
            var view = samples.View(Radio, false, time.GetUtcNow());
            Assert.Equal(parts, view.Last.Select(c => c.Value.Part));
            Assert.Equal(parts.Where((_, i) => (mask & (1 << i)) != 0), view.Current.Select(c => c.Value.Part));
            Assert.Throws<NotSupportedException>(() => ((IList<RecordedCell>)view.Current).Clear());
        }
        Assert.All(baseline, item => Assert.Equal(time.GetUtcNow().AddMinutes(-7), item.EvidenceAt));
    }

    [Fact]
    public void SystemCacheAndChargeChangesReplaceEvidenceWithoutRefreshingTheGauge()
    {
        var samples = new Telemetry(time: time);
        samples.RememberCache(68, time.GetUtcNow());
        var cache = samples.Last;
        samples.RememberCache(61, time.GetUtcNow());
        Assert.Equal(68, Assert.Single(cache).Value.Percent);
        Assert.Equal(61, Assert.Single(samples.Last).Value.Percent);
        var first = time.Cell(59, source: Origin.Windows);
        samples.Apply(Observation.Report(first), time.GetUtcNow());
        var live = samples.Last;
        time.Advance(2);
        samples.Apply(Observation.Report(time.Cell(59, charge: ChargeState.Charging, source: Origin.Windows)), time.GetUtcNow());
        Assert.Equal(ChargeState.NotCharging, Assert.Single(live).Value.Charge);
        var mark = Assert.Single(samples.Last);
        Assert.Equal(ChargeState.Charging, mark.Value.Charge);
        Assert.Equal(first.ReadAt, mark.EvidenceAt);
    }

    [Fact]
    public async Task TheTrayAndRemindersShareOneFreshnessDecision()
    {
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(time.Cell(7))));
        var options = new Preferences { Sort = ListOrder.Custom, HistoryDays = 1 };
        var alerts = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [adapter], options, time);
        await monitor.RefreshAsync();
        time.Advance(10);
        var current = monitor.ReviewReminders(alerts);
        Assert.Equal(time.GetUtcNow(), current.CapturedAt);
        Assert.Equal(ListOrder.Custom, current.Order);
        Assert.Equal(1, current.HistoryDays);
        Assert.Equal(7, DeviceLayout.TrayCard(current.Cards)?.Percent);
        Assert.Equal(7, Assert.Single(alerts.Sent).Percent);
        time.Advance();
        var stale = monitor.ReviewReminders(alerts);
        Assert.Null(DeviceLayout.TrayCard(stale.Cards));
        Assert.Single(alerts.Sent);
        Assert.Equal(7, DeviceLayout.TrayCard(current.Cards)?.Percent);
    }

    [Fact]
    public async Task ACorruptPayloadCannotChangeThePairedChildOrItsPreferences()
    {
        var binding = new string('A', 32);
        var report = Observation.Report(time.Cell(62)) with { BindingToken = binding };
        var brand = new TestBrand((_, _) => Task.FromResult(report));
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [brand], new(), time);
        await monitor.RefreshAsync();
        var id = Assert.Single(monitor.Snapshot()).Id;
        monitor.Configure(id, new(Alias: "旧设备"));
        time.Advance();
        foreach (var invalid in new[]
        {
            Observation.Report(time.Cell(101)),
            Observation.Report(time.Cell(1), time.Cell(5)),
            Observation.Report(time.Cell(3) with { ReadAt = time.GetUtcNow().AddSeconds(1) }),
            Observation.Report(time.Cell(9) with { Charge = (ChargeState)255 }),
            Observation.Report(time.Cell(22) with { ReadAt = default, SampledAt = null }),
            Observation.Report(time.Cell(31) with { SampledAt = DateTimeOffset.MinValue }),
            Observation.Report(time.Cell(40) with { Source = Origin.Windows }),
            Observation.Report(time.Cell(41, source: Origin.Windows)),
            Observation.Report(time.Cell(42, source: Origin.Gatt)),
            Observation.Report(time.Cell(43)) with { RadioLink = new(true, binding) },
            Observation.Report(time.Cell(44)) with { RadioLink = new(false) },
            Observation.Report(time.Cell(45)) with { ReportedKind = (DeviceKind)177 },
            Observation.Report(time.Cell(46)) with { ConfirmAfterWake = true },
            Observation.Report(time.Cell(33, "a"), time.Cell(28, "b", source: Origin.Gatt)),
            Observation.Report(time.Cell(10)) with { Absent = null! },
            Observation.Report() with { Cells = null! },
            Observation.Report()
        })
        {
            report = invalid with { BindingToken = new string('B', 32) };
            await monitor.RefreshAsync(true);
            var card = Assert.Single(monitor.Snapshot());
            Assert.Equal(id, card.Id);
            Assert.Equal("旧设备", card.Title);
            Assert.Equal(binding, monitor.Settings.Bindings[Radio.Id]);
            Assert.Equal(62, Assert.Single(card.Active.Last).Value.Percent);
            Assert.Null(card.Percent);
            Assert.Equal(Failure.InvalidReport, card.Active.Error);
        }
    }

    [Fact]
    public void ReplayingTheSameZeroIsNotAnIndependentConfirmation()
    {
        var data = new Telemetry();
        data.Apply(Observation.Report(time.Cell(77)), time.GetUtcNow());
        time.Advance();
        var same = Observation.Report(time.Cell(0));
        data.Apply(same, time.GetUtcNow());
        time.Advance();
        data.Apply(same, time.GetUtcNow());
        var pending = data.View(Radio, false, time.GetUtcNow());
        Assert.Equal(Failure.Pending, pending.Error);
        Assert.Equal(77, Assert.Single(pending.Last).Value.Percent);
        data.Apply(Observation.Report(time.Cell(0)), time.GetUtcNow());
        Assert.Equal(0, data.View(Radio, false, time.GetUtcNow()).Percent);
    }

    [Fact]
    public void ASeparatePartCannotClearAPendingZero()
    {
        var data = new Telemetry();
        data.Apply(Observation.Report(time.Cell(80, "a"), time.Cell(65, "b")), time.GetUtcNow());
        time.Advance();
        data.Apply(Observation.Report(time.Cell(0, "a")), time.GetUtcNow());
        time.Advance();
        data.Apply(Observation.Report(time.Cell(50, "b")), time.GetUtcNow());
        var current = data.View(Radio, false, time.GetUtcNow()).Current;
        Assert.Equal("b", Assert.Single(current).Value.Part);
        data.Apply(Observation.Report(time.Cell(0, "a")), time.GetUtcNow());
        Assert.Equal(0, data.View(Radio, false, time.GetUtcNow()).Percent);
    }

    [Fact]
    public void ContradictoryReadingsCannotPublishACompositeOrChangeHistory()
    {
        var data = new Telemetry();
        var original = time.Cell(54);
        Assert.True(data.Apply(Observation.Report(original), time.GetUtcNow()));
        time.Advance();
        foreach (var invalid in new[]
        {
            Observation.Report(time.Cell(11) with { ReadAt = default, SampledAt = null }),
            Observation.Report(time.Cell(12) with { SampledAt = DateTimeOffset.MinValue }),
            Observation.Report(time.Cell(13) with { Source = Origin.Windows }),
            Observation.Report(time.Cell(14, "left"), time.Cell(15, "right", source: Origin.Gatt)),
            Observation.Report(time.Cell(16)) with { Absent = null! },
            Observation.Report(time.Cell(17)) with { Cells = null! },
            Observation.Report(time.Cell(18)) with { Absent = [null!] },
            Observation.Report(time.Cell(19), null!)
        })
        {
            Assert.False(invalid.IsValidUpdate(time.GetUtcNow()));
            Assert.False(data.Apply(invalid, time.GetUtcNow()));
            Assert.Equal(original, Assert.Single(data.Last).Value);
            Assert.Empty(data.View(Radio, false, time.GetUtcNow()).Current);
        }
        Assert.True(data.Apply(Observation.Report(time.Cell(63)), time.GetUtcNow()));
        Assert.Equal(63, data.View(Radio, false, time.GetUtcNow()).Percent);
    }

    [Fact]
    public void FirstAndLastPartStillConflictAtTheLimit()
    {
        var all = Enumerable.Range(0, Observation.MaxParts).Select(i =>
            time.Cell(i, "g" + i, source: Origin.Gatt)).ToArray();
        Assert.True(Observation.Report(all).IsValidUpdate(time.GetUtcNow()));
        Assert.False(Observation.Report([.. all[..^1], all[0]]).IsValidUpdate(time.GetUtcNow()));
        var gaps = all.Select(c => new AbsentBattery(c.Part, time.GetUtcNow())).ToArray();
        var snapshot = Observation.Report(all[..16]) with { Absent = gaps[16..] };
        Assert.True(snapshot.IsValidUpdate(time.GetUtcNow()));
        Assert.False((snapshot with { Absent = [.. gaps[16..^1], gaps[0]] }).IsValidUpdate(time.GetUtcNow()));
        Assert.False((snapshot with { Absent = [.. gaps[16..^1], gaps[16]] }).IsValidUpdate(time.GetUtcNow()));
    }

    [Fact]
    public void APartLimitOverflowCannotPoisonSubsequentPreferenceWrites()
    {
        var data = new Telemetry();
        var many = Enumerable.Range(0, 32).Select(i => time.Cell(72, $"part-{i}")).ToArray();
        Assert.True(data.Apply(Observation.Report(many), time.GetUtcNow()));
        time.Advance();
        Assert.False(data.Apply(Observation.Report(time.Cell(41, "extra")), time.GetUtcNow()));
        Assert.Equal(32, data.Last.Count);
        Assert.Equal(Failure.InvalidReport, data.View(Radio, false, time.GetUtcNow()).Error);
        Assert.True(data.Apply(Observation.Report(time.Cell(65, "part-3")), time.GetUtcNow()));
        Assert.Equal(65, data.View(Radio, false, time.GetUtcNow()).Percent);
    }
}
