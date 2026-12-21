using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class EvidenceTests
{
    private static readonly Endpoint Radio = new(new("receiver", LinkKind.Receiver, 1),
        "fixture", DeviceKind.Mouse, LinkState.Unknown);
    private readonly Clock time = new();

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
