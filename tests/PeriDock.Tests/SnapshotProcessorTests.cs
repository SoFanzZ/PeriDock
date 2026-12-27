using PeriDock.Application;
using PeriDock.Application.BatteryEngine;
using PeriDock.Application.Services;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class SnapshotProcessorTests
{
    private static readonly Endpoint Radio = new(new("fixture", LinkKind.Receiver), "mouse",
        DeviceKind.Mouse, LinkState.Unknown);

    [Fact]
    public async Task PresentationNeverConsumesAReminderWritesHistoryOrReschedulesHardware()
    {
        var clock = new Clock();
        var inventory = new Inventory(Radio);
        int calls = 0;
        var source = new TestBrand((_, _) =>
        {
            calls++;
            return Task.FromResult(Observation.Report(clock.Cell(12)));
        });
        await using var monitor = new DeviceMonitor(inventory, [source], new(), clock);
        var archive = new BatteryHistory(null, clock.GetUtcNow(), clock: clock);
        var alerts = new Notifications();
        await monitor.RefreshAsync();
        var updates = new List<SnapshotReason>();
        monitor.SnapshotRequested += updates.Add;
        int saves = 0;
        monitor.SaveRequested += _ => saves++;
        var preferences = monitor.DesktopSettings;
        preferences.SetOrder(ListOrder.Custom);
        preferences.SetTheme(ColorTheme.Chestnut);
        preferences.SetTheme(ColorTheme.Chestnut);
        preferences.SetUpdateChecks(!monitor.Settings.CheckUpdatesOnStartup);
        preferences.SetUpdateSource(!monitor.Settings.PreferGitee);
        preferences.SetTaskbarTransparency(!monitor.Settings.TransparentTaskbar);
        monitor.Configure(Radio.Id, new("alias", TaskbarColor: 0x123456, ShowOnTaskbar: true));
        monitor.Pin(Radio.Id);
        Assert.Equal(7, saves);
        Assert.Equal(3, updates.Count);
        Assert.All(updates, reason => Assert.Equal(SnapshotReason.Presentation, reason));
        for (int i = 0; i < 50; i++)
        {
            var result = SnapshotProcessor.Process(monitor, SnapshotReason.Presentation, true, alerts, archive);
            Assert.Null(result.HistoryWrite);
            Assert.Null(result.Schedule);
            var card = Assert.Single(result.State.Cards);
            Assert.Equal(12, card.Percent);
            Assert.Equal("alias", card.Title);
            Assert.Equal(ListOrder.Custom, result.State.Order);
        }
        Assert.Equal(7, saves);
        Assert.Empty(archive.Snapshot().Series);
        Assert.Empty(alerts.Sent);

        // The background cycle has no window or tray visibility prerequisite.
        var first = SnapshotProcessor.Process(monitor, SnapshotReason.Monitoring, true, alerts, archive);
        Assert.NotNull(first.Schedule);
        Assert.Single(first.HistoryWrite!.Series);
        Assert.Single(alerts.Sent);
        var second = SnapshotProcessor.Process(monitor, SnapshotReason.Monitoring, true, alerts, archive);
        Assert.Null(second.HistoryWrite);
        Assert.Single(alerts.Sent);
        Assert.Equal(1, inventory.ScanCount);
        Assert.Equal(1, calls);

        monitor.Configure(Radio.Id, monitor.Settings.For(Radio.Id) with { Paused = true });
        Assert.Equal(SnapshotReason.Monitoring, updates[^1]);
        var paused = SnapshotProcessor.Process(monitor, SnapshotReason.Monitoring, false, alerts, archive);
        Assert.Null(Assert.Single(paused.State.Cards).Percent);
        Assert.Equal(default(MonitorSchedule), paused.Schedule);
        Assert.Single(alerts.Sent);
    }

    [Fact]
    public void DispatcherCoalescesConcurrentRequestsWithoutDowngradingDeviceChanges()
    {
        var queue = new PendingSnapshots();
        int dispatched = 0;
        Parallel.For(0, 200, i =>
        {
            if (queue.Request(i == 75 ? SnapshotReason.Monitoring : SnapshotReason.Presentation))
                Interlocked.Increment(ref dispatched);
        });
        Assert.Equal(1, dispatched);
        Assert.Equal(SnapshotReason.Monitoring, queue.Take());
        Assert.Null(queue.Take());
        Assert.True(queue.Request(SnapshotReason.Presentation));
        Assert.Equal(SnapshotReason.Presentation, queue.Take());
        Assert.Throws<ArgumentOutOfRangeException>(() => queue.Request((SnapshotReason)999));
        Assert.Null(queue.Take());
    }

    [Fact]
    public void DisplayableDoesNotImplyMeasurableOrPermitted()
    {
        var clock = new Clock();
        var now = clock.GetUtcNow();
        var system = new RecordedCell(clock.Cell(75, source: Origin.Windows), now);
        var view = new ChannelView(Radio, LinkState.Online, Failure.None, [system], [system], false);
        Assert.Equal(75, view.Percent);
        Assert.Null(ReadingPolicy.ForHistory(view, system, now));
        var actual = new RecordedCell(clock.Cell(72), now);
        view = view with { Last = [actual], Current = [actual] };
        Assert.Equal(actual.Value, ReadingPolicy.ForHistory(view, actual, now));
        Assert.Null(ReadingPolicy.ForHistory(view, actual, now.AddSeconds(-1)));
        foreach (var blocked in new[] { view with { State = LinkState.Offline }, view with { Discovered = false },
            view with { Paused = true }, view with { BusReleased = true }, view with { Error = Failure.Timeout } })
        {
            Assert.Null(blocked.Percent);
            Assert.Null(ReadingPolicy.ForHistory(blocked, actual, now));
        }
        var overlay = actual with { PowerObservedAt = now, Value = actual.Value with { Charge = ChargeState.Charging } };
        Assert.False(ReadingPolicy.CanForecast(overlay, now));
        Assert.Equal(actual.Value, ReadingPolicy.ForHistory(view, overlay, now));
        Assert.Null(ReadingPolicy.ForHistory(view, overlay with { Value = overlay.Value with { Percent = 54 } }, now));
        Assert.Null(ReadingPolicy.ForHistory(view, overlay with { Value = overlay.Value with { Part = "left" } }, now));
    }

    [Fact]
    public async Task SettingsWritesAreAtomicAndDoNotOutliveTheMonitor()
    {
        var monitor = new DeviceMonitor(new Inventory(), [], new(), new Clock());
        var desktop = monitor.DesktopSettings;
        var saves = new List<Preferences>();
        monitor.SaveRequested += saves.Add;
        await using (monitor)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => desktop.SetOrder((ListOrder)999));
            Assert.Empty(saves);
            await Task.WhenAll(Task.Run(() => desktop.SetTheme(ColorTheme.Graphite)),
                Task.Run(() => monitor.Configure("other", new("alias"))));
            Assert.Equal(2, saves.Count);
            Assert.Equal(ColorTheme.Graphite, saves[^1].Theme);
            Assert.Equal("alias", saves[^1].For("other").Alias);
        }
        desktop.SetTheme(ColorTheme.Iris);
        Assert.Equal(2, saves.Count);
    }
}
