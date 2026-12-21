using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class IsolationTests
{
    private readonly Clock clock = new();
    private static readonly Endpoint Receiver = new(new("bridge", LinkKind.Receiver, 1),
        "同型号", DeviceKind.Mouse, LinkState.Unknown);

    [Fact]
    public async Task AChangedBindingStartsWithCleanReadingsAndPreferences()
    {
        string token = new('A', 32);
        int level = 8;
        var brand = new TestBrand((_, _) => Task.FromResult(
            Observation.Report(clock.Cell(level)) with { BindingToken = token }));
        await using var monitor = new DeviceMonitor(new Inventory(Receiver), [brand], new(), clock);
        await monitor.RefreshAsync();
        var original = Assert.Single(monitor.Snapshot());
        monitor.Configure(original.Id, new(Alias: "先前的鼠标", Low: 15));
        monitor.Pin(original.Id);
        monitor.ReviewReminders(new Notifications());
        await monitor.RefreshAsync(true);
        Assert.Equal("先前的鼠标", Assert.Single(monitor.Snapshot()).Title);
        level = 80;
        token = new('B', 32);
        await monitor.RefreshAsync(true);
        var rebound = Assert.Single(monitor.Snapshot());
        Assert.NotEqual(original.Id, rebound.Id);
        Assert.NotEqual("先前的鼠标", rebound.Title);
        Assert.Equal(20, rebound.Options.Low);
        Assert.False(rebound.Pinned);
        Assert.Equal(80, rebound.Percent);
        Assert.Equal(2, monitor.Settings.Last.Count);
        Assert.Equal(8, monitor.Settings.Last[original.Id].Single().Value.Percent);
    }

    [Fact]
    public async Task VendorHandoffWaitsForIoAndStopsOnlySharedBus()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int first = 0, other = 0;
        var brand = new TestBrand(async (e, token) =>
        {
            if (e.BusId == "bridge")
            {
                if (Interlocked.Increment(ref first) == 1)
                {
                    using var registration = token.Register(() => canceled.TrySetResult());
                    entered.SetResult();
                    await finish.Task;
                }
            }
            else Interlocked.Increment(ref other);
            return Observation.Report(clock.Cell(45));
        });
        var inv = new Inventory(Receiver, Receiver with { Key = new("bridge", LinkKind.Receiver, 2) },
            Receiver with { Key = new("other", LinkKind.Receiver, 1) });
        await using var monitor = new DeviceMonitor(inv, [brand], new(), clock);
        var poll = monitor.RefreshAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var handoff = monitor.ReleaseBusAsync("bridge");
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(handoff.IsCompleted);
        finish.SetResult();
        Assert.True(await handoff);
        await poll;
        await monitor.RefreshAsync(true);
        Assert.Equal(2, other);
        Assert.Equal(1, first);
        Assert.Equal(2, monitor.Snapshot().Count(x => x.Paused));
        monitor.RestoreBus("bridge");
        await monitor.RefreshAsync();
        Assert.Equal(3, first);
    }

    [Fact]
    public void PartialReconnectDoesNotReactivateCachedCase()
    {
        var telemetry = new Telemetry();
        telemetry.Apply(Observation.Report(clock.Cell(1, "case"), clock.Cell(23, "right")), clock.GetUtcNow());
        telemetry.Invalidate(LinkState.Offline, Failure.Disconnected);
        clock.Advance();
        telemetry.Apply(Observation.Report(clock.Cell(25, "right")), clock.GetUtcNow());
        var view = telemetry.View(Receiver, false, clock.GetUtcNow());
        Assert.Equal(2, view.Last.Count);
        Assert.Equal(25, view.Percent);
        Assert.Equal("right", Assert.Single(view.Current).Value.Part);
    }

    [Fact]
    public async Task SubscriptionClosesOnceAndLatePushesDoNotCrossSessions()
    {
        var peer = new Endpoint(new("ble", LinkKind.BluetoothLE), "键盘", DeviceKind.Keyboard, LinkState.Online);
        var inventory = new Inventory(peer);
        var adapter = new PushBrand(clock);
        await using (var monitor = new DeviceMonitor(inventory, [adapter], new(), clock))
        {
            await monitor.RefreshAsync();
            var late = adapter.Update;
            adapter.Update!(Observation.Report(clock.Cell(52)));
            Assert.Equal(52, Assert.Single(monitor.Snapshot()).Percent);
            inventory.Items = [];
            await monitor.RefreshAsync();
            Assert.Equal(1, adapter.Closed);
            inventory.Items = [peer];
            await monitor.RefreshAsync();
            clock.Advance();
            late!(Observation.Report(clock.Cell(2)));
            Assert.Equal(76, Assert.Single(monitor.Snapshot()).Percent);
            Assert.Equal(2, adapter.Subscriptions);
        }
        Assert.Equal(2, adapter.Closed);
    }

    private sealed class PushBrand(Clock clock) : IDeviceAdapter
    {
        private sealed class Lease(Action release) : IAsyncDisposable
        {
            public ValueTask DisposeAsync() { release(); return ValueTask.CompletedTask; }
        }

        public int Subscriptions, Closed;
        public Action<Observation>? Update;
        public string Protocol => "test-push";
        public Capability Capabilities(Endpoint endpoint) => Capability.Notifications;
        public bool Matches(Endpoint endpoint) => true;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken ct) =>
            Task.FromResult(Observation.Report(clock.Cell(76)));
        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken ct)
        {
            Update = update;
            Subscriptions++;
            return ValueTask.FromResult<IAsyncDisposable?>(new Lease(() => Closed++));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
