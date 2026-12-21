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
            return Reads == 1 ? new(Finish.Task) : ValueTask.FromResult<IAsyncDisposable?>(null);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task AnExpiredSubscriptionCannotInjectUpdatesIntoAnOtherwiseLiveSession()
    {
        var adapter = new LateSubscription(time);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time, TimeSpan.FromMilliseconds(700));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await monitor.RefreshAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.NotNull(adapter.Push);
            Assert.Equal(62, Assert.Single(monitor.Snapshot()).Percent);
            time.Advance();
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
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), time, TimeSpan.FromMilliseconds(750));
        await monitor.RefreshAsync();
        try
        {
            inventory.Items = [];
            await monitor.RefreshAsync();
            await closing.Task.WaitAsync(TimeSpan.FromSeconds(3));
            inventory.Items = [Peer];
            await monitor.RefreshAsync();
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
