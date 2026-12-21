using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class MonitorTests
{
    private readonly Clock time = new();
    private static readonly Endpoint Mouse = new(new("one", LinkKind.Receiver, 1), "示例", DeviceKind.Mouse, LinkState.Unknown);

    [Fact]
    public async Task ExtensionNeedsOnlyTestBrandAndRegistration()
    {
        var sink = new Notifications();
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(time.Cell(18))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(18, Assert.Single(monitor.Snapshot()).Percent);
        monitor.ReviewReminders(sink);
        Assert.Equal(AlertSeverity.Low, Assert.Single(sink.Sent).Severity);
    }

    [Fact]
    public async Task HysteresisSurvivesRestart()
    {
        int battery = 23;
        var sink = new Notifications();
        TestBrand Brand() => new((_, _) => Task.FromResult(Observation.Report(time.Cell(battery))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [Brand()], new(), time);
        foreach (var n in new[] { 23, 19, 21, 19, 9, 26, 19 })
        {
            battery = n;
            time.Advance();
            await monitor.RefreshAsync(true);
            monitor.ReviewReminders(sink);
        }
        await using var restarted = new DeviceMonitor(new Inventory(Mouse), [Brand()], monitor.Settings, time);
        await restarted.RefreshAsync();
        restarted.ReviewReminders(sink);
        Assert.Equal([AlertSeverity.Low, AlertSeverity.Critical, AlertSeverity.Low], sink.Sent.Select(x => x.Severity));
    }

    [Fact]
    public async Task RecheckAfterFullScreenAndSuppressFailures()
    {
        var sink = new Notifications { MayInterrupt = false };
        var report = Observation.Report(time.Cell(5));
        var brand = new TestBrand((_, _) => Task.FromResult(report));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], new(), time);
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        time.Advance(11);
        sink.MayInterrupt = true;
        monitor.ReviewReminders(sink);
        foreach (var sample in new[]
        {
            Observation.Report(time.Cell(5, charge: ChargeState.Charging)),
            Observation.Report(time.Cell(5, charge: ChargeState.Unknown)),
            Observation.Fault(Failure.Disconnected, LinkState.Offline),
            Observation.Fault(Failure.Busy), Observation.Fault(Failure.InvalidReport)
        })
        {
            report = sample;
            await monitor.RefreshAsync(true);
            monitor.ReviewReminders(sink);
        }
        Assert.Empty(sink.Sent);
        report = Observation.Report(time.Cell(5));
        await monitor.RefreshAsync(true);
        sink.Available = false;
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        sink.Available = true;
        monitor.ReviewReminders(sink);
        Assert.Equal(AlertSeverity.Critical, Assert.Single(sink.Sent).Severity);
    }

    [Fact]
    public async Task HideDoesNotPauseButPauseStopsAllReads()
    {
        int calls = 0;
        var brand = new TestBrand((_, _) =>
        {
            calls++;
            return Task.FromResult(Observation.Report(time.Cell(16)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], new(), time);
        var sink = new Notifications();
        monitor.Configure(Mouse.Id, new(Hidden: true));
        await monitor.RefreshAsync(true);
        Assert.Null(DeviceLayout.TrayCard(monitor.Snapshot()));
        monitor.ReviewReminders(sink);
        Assert.Single(sink.Sent);
        monitor.Configure(Mouse.Id, new(Paused: true));
        await monitor.RefreshAsync(true);
        Assert.Equal(1, calls);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        monitor.Configure(Mouse.Id, new());
        await monitor.RefreshAsync();
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task LateSessionCannotOverwriteNewConnection()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        int count = 0;
        var brand = new TestBrand((_, _) =>
        {
            if (Interlocked.Increment(ref count) > 1) return Task.FromResult(Observation.Report(time.Cell(64)));
            started.SetResult();
            return late.Task;
        });
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], new(), time);
        var one = monitor.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        monitor.Suspend();
        await one.WaitAsync(TimeSpan.FromSeconds(3));
        var two = monitor.ResumeAsync();
        late.SetResult(Observation.Report(time.Cell(4)));
        await two;
        Assert.Equal(64, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task AStuckReceiverIsSerializedEvenAfterTimeout()
    {
        var late = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var independent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deadlines = new FakeTimeProvider(time.GetUtcNow());
        int calls = 0;
        var brand = new TestBrand((e, _) =>
        {
            if (e.BusId == "two") return Task.FromResult(Observation.Report(time.Cell(77)));
            Interlocked.Increment(ref calls);
            entered.TrySetResult();
            return late.Task;
        });
        var devices = new Inventory(Mouse, Mouse with { Key = new("one", LinkKind.Receiver, 2) },
            Mouse with { Key = new("two", LinkKind.Receiver) });
        await using var monitor = new DeviceMonitor(devices, [brand], new(), deadlines, TimeSpan.FromMilliseconds(250));
        monitor.Changed += () =>
        {
            if (monitor.Snapshot().Any(c => c.Device.BusId == "two" && c.Percent == 77))
                independent.TrySetResult();
        };
        try
        {
            var refresh = monitor.RefreshAsync();
            await Task.WhenAll(entered.Task, independent.Task).WaitAsync(TimeSpan.FromSeconds(6));
            deadlines.Advance(TimeSpan.FromMilliseconds(249));
            Assert.False(refresh.IsCompleted);
            Assert.DoesNotContain(monitor.Snapshot(), c => c.Active.Error == Failure.Timeout);
            deadlines.Advance(TimeSpan.FromMilliseconds(1));
            await refresh.WaitAsync(TimeSpan.FromSeconds(6));
            Assert.Equal(1, calls);
            Assert.Equal(2, monitor.Snapshot().Count(x => x.Active.Error == Failure.Timeout));
            Assert.Equal(77, DeviceLayout.TrayCard(monitor.Snapshot())!.Percent);
            await monitor.RefreshAsync();
            Assert.Equal(1, calls);
        }
        finally { late.TrySetResult(Observation.Report(time.Cell(1))); }
    }
}
