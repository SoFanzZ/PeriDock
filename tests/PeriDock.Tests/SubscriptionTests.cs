using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class SubscriptionTests
{
    private readonly Clock time = new();
    private static readonly Endpoint Peer = new(new("peer", LinkKind.BluetoothLE), "fixture", DeviceKind.Headset, LinkState.Online);

    private sealed class Lease(Func<ValueTask> close) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => close();
    }

    private sealed class LateSubscription(Clock time) : IDeviceAdapter
    {
        public int Reads { get; private set; }
        public string Protocol => "fixture";
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<IAsyncDisposable?> Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Action<Observation>? Push { get; private set; }
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) => Capability.Percent | Capability.Notifications;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Observation.Report(time.Cell(62)));
        }
        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken token)
        {
            Push = update;
            Entered.TrySetResult();
            return Reads == 1 ? new(Finish.Task) : ValueTask.FromResult<IAsyncDisposable?>(null);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ImmediateUpdate(Clock time) : IDeviceAdapter
    {
        public bool Decline { get; set; }
        public List<Action<Observation>> Callbacks { get; } = [];
        public string Protocol => "fixture";
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) => Capability.Notifications | Capability.Percent;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken ct) =>
            Task.FromResult(Observation.Report(time.Cell(80)));

        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken ct)
        {
            Callbacks.Add(update);
            // Some devices send their first battery value before completing the subscription operation.
            update(Observation.Report(time.Cell(15)));
            if (Decline) throw new DeviceException(Failure.Busy);
            return ValueTask.FromResult<IAsyncDisposable?>(new Lease(() => ValueTask.CompletedTask));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task InitialPushIsPublishedOnlyAfterRegistrationSucceeds()
    {
        var adapter = new ImmediateUpdate(time);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(15, Assert.Single(monitor.Snapshot()).Percent);
        var sink = new Notifications();
        monitor.ReviewReminders(sink);
        Assert.Equal(15, Assert.Single(sink.Sent).Percent);
        await monitor.RefreshAsync(true);
        Assert.Single(adapter.Callbacks);
    }

    [Fact]
    public async Task ExplicitRetryCannotReviveCallbacksFromAnEarlierRefusal()
    {
        var adapter = new ImmediateUpdate(time) { Decline = true };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(80, Assert.Single(monitor.Snapshot()).Percent);
        time.Advance(10);
        await monitor.RefreshAsync();
        Assert.Single(adapter.Callbacks);
        adapter.Decline = false;
        await monitor.RefreshAsync(true);
        Assert.Equal(2, adapter.Callbacks.Count);
        Assert.Equal(15, Assert.Single(monitor.Snapshot()).Percent);
        time.Advance();
        adapter.Callbacks[0](Observation.Report(time.Cell(6)));
        Assert.Equal(15, Assert.Single(monitor.Snapshot()).Percent);
        adapter.Callbacks[1](Observation.Report(time.Cell(56)));
        Assert.Equal(56, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task ARegistrationBurstIsBoundedAndNeverExposesProvisionalData()
    {
        var adapter = new LateSubscription(time);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time);
        var ready = monitor.RefreshAsync();
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(4));
            var callback = Assert.IsType<Action<Observation>>(adapter.Push);
            callback(Observation.Report(time.Cell(1, "discarded")));
            for (int index = 0; index < Observation.MaxParts; index++)
                callback(Observation.Report(time.Cell(50 + index)));
            Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
            var sink = new Notifications();
            monitor.ReviewReminders(sink);
            Assert.Empty(sink.Sent);
        }
        finally
        {
            adapter.Finish.TrySetResult(new Lease(() => ValueTask.CompletedTask));
            await ready.WaitAsync(TimeSpan.FromSeconds(5));
        }
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(50 + Observation.MaxParts - 1, card.Percent);
        Assert.Single(card.Active.Last);
    }

    [Fact]
    public async Task AnExpiredSubscriptionCannotInjectUpdatesIntoAnOtherwiseLiveSession()
    {
        var adapter = new LateSubscription(time);
        var deadlines = new FakeTimeProvider(time.GetUtcNow());
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), deadlines, TimeSpan.FromMilliseconds(700));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var setup = monitor.RefreshAsync();
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            deadlines.Advance(TimeSpan.FromMilliseconds(700));
            await setup.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(adapter.Push);
            Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
            time.Advance();
            deadlines.Advance(TimeSpan.FromMinutes(1));
            adapter.Push(Observation.Report(time.Cell(3)));
            Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
            var alerts = new Notifications();
            monitor.ReviewReminders(alerts);
            Assert.Empty(alerts.Sent);
        }
        finally
        {
            adapter.Finish.TrySetResult(new Lease(() => { closed.TrySetResult(); return ValueTask.CompletedTask; }));
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(4));
        }
    }

    [Fact]
    public async Task ReconnectionWaitsUntilTheOldNotificationLeaseHasClosed()
    {
        var adapter = new LateSubscription(time);
        var inventory = new Inventory(Peer);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        adapter.Finish.SetResult(new Lease(async () =>
        {
            closing.SetResult();
            await finish.Task;
        }));
        var deadlines = new FakeTimeProvider(time.GetUtcNow());
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), deadlines, TimeSpan.FromMilliseconds(750));
        await monitor.RefreshAsync();
        try
        {
            inventory.Items = [];
            await monitor.RefreshAsync();
            await closing.Task.WaitAsync(TimeSpan.FromSeconds(3));
            inventory.Items = [Peer];
            var waiting = monitor.RefreshAsync();
            deadlines.Advance(TimeSpan.FromMilliseconds(750));
            await waiting.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(1, adapter.Reads);
            Assert.Equal(Failure.Timeout, Assert.Single(monitor.Snapshot()).Active.Error);
        }
        finally { finish.TrySetResult(); }
        await monitor.RefreshAsync(true);
        Assert.Equal(2, adapter.Reads);
        Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task ARefusedNotificationRegistrationCannotDeliverValues()
    {
        var adapter = new LateSubscription(time);
        adapter.Finish.SetResult(null);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time);
        await monitor.RefreshAsync();
        Assert.NotNull(adapter.Push);
        time.Advance();
        adapter.Push(Observation.Report(time.Cell(2)));
        Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task LateResourcesAreFullyReleasedBeforeTheNextOwnerTakesTheSameBus()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(10));
        using var parent = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliver = new TaskCompletionSource<IAsyncDisposable>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int releases = 0;
        var late = runner.RunAsync("radio", _ => { started.SetResult(); return deliver.Task; }, parent.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await parent.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late);
        deliver.SetResult(new Lease(async () =>
        {
            Interlocked.Increment(ref releases);
            closing.SetResult();
            await closed.Task;
        }));
        await closing.Task.WaitAsync(TimeSpan.FromSeconds(3));
        try
        {
            Assert.Equal(1, runner.ActiveBuses);
            Assert.True(await runner.RunAsync("other", _ => Task.FromResult(true), CancellationToken.None));
            var next = runner.RunAsync("radio", _ => Task.FromResult(closed.Task.IsCompleted), CancellationToken.None);
            Assert.False(next.IsCompleted);
            closed.SetResult();
            Assert.True(await next.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Equal(1, releases);
            Assert.Equal(0, runner.ActiveBuses);
        }
        finally { closed.TrySetResult(); }
    }
}
