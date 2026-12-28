using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

[Collection(nameof(BlockingWorkerFixtures))]
public sealed class DeadlineTests
{
    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class LateReader : IDeviceAdapter
    {
        public readonly TaskCompletionSource Entered = Signal();
        public readonly TaskCompletionSource Released = Signal();
        public readonly TaskCompletionSource<Observation> Reply = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Protocol => "delayed-test-only";
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) => Capability.Percent;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken token)
        {
            Entered.TrySetResult();
            return Reply.Task; // Simulate a native operation which ignores cancellation.
        }
        public ValueTask DisposeAsync()
        {
            Released.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShutdownDoesNotReleaseLateReaderOrAdmitItsResult(bool exceedShutdownBudget)
    {
        var clock = new FakeTimeProvider();
        var device = new Endpoint(new("slow", LinkKind.Cable), "fixture", DeviceKind.Mouse, LinkState.Online);
        var adapter = new LateReader();
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter], new(), clock);
        var refresh = monitor.RefreshAsync(true);
        await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        clock.Advance(TimeSpan.FromSeconds(6));
        await refresh.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(Failure.Timeout, Assert.Single(monitor.Snapshot()).Active.Error);
        var faults = new List<Failure>();
        monitor.Fault += faults.Add;
        var first = monitor.DisposeAsync().AsTask();
        var second = monitor.DisposeAsync().AsTask();
        try
        {
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
            if (exceedShutdownBudget)
            {
                clock.Advance(TimeSpan.FromSeconds(3));
                await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(3));
                Assert.Equal(Failure.Timeout, Assert.Single(faults));
            }
            Assert.False(adapter.Released.Task.IsCompleted);
        }
        finally
        {
            var now = clock.GetUtcNow();
            adapter.Reply.TrySetResult(Observation.Report(new Cell(Cell.Main, 7, null, Origin.VendorHid,
                now, now, ChargeState.NotCharging)));
        }
        await Task.WhenAll(first, second, adapter.Released.Task).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(exceedShutdownBudget ? 1 : 0, faults.Count);
    }

    [Fact]
    public async Task FaultInNativeCancellationDoesNotEscapeOrAbandonReturnedLease()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(10));
        using var session = new CancellationTokenSource();
        var entered = Signal();
        var threw = Signal();
        var pending = new TaskCompletionSource<Lease>(TaskCreationOptions.RunContinuationsAsynchronously);
        var lease = new Lease();
        var first = runner.RunAsync("radio", token =>
        {
            token.Register(() =>
            {
                threw.TrySetResult();
                throw new InvalidOperationException("Synthetic cancel failure");
            });
            entered.SetResult();
            return pending.Task;
        }, session.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.CancelAsync().WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await threw.Task.WaitAsync(TimeSpan.FromSeconds(5));
        pending.SetResult(lease);
        Assert.Equal(1, await runner.RunAsync("radio", _ => Task.FromResult(lease.Closed), CancellationToken.None));
        Assert.Equal(0, runner.ActiveBuses);
    }

    private sealed class Lease : IAsyncDisposable
    {
        public int Closed { get; private set; }
        public ValueTask DisposeAsync() { Closed++; return ValueTask.CompletedTask; }
    }

    [Fact]
    public async Task ExpiredWaitersRetireBeforeTheNextSuccessfulHandoff()
    {
        var clock = new FakeTimeProvider();
        var runner = new QueryRunner(TimeSpan.FromSeconds(6), clock);
        int unexpectedCalls = 0;
        for (int round = 0; round < 32; round++)
        {
            var entered = Signal();
            var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var owner = runner.RunAsync("radio", _ => { entered.SetResult(); return pending.Task; }, default);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
                var waiters = Enumerable.Range(0, 16).Select(_ => runner.RunAsync("radio",
                    token => Task.FromResult(Interlocked.Increment(ref unexpectedCalls)), default)).ToArray();
                clock.Advance(TimeSpan.FromSeconds(6));
                foreach (var expired in waiters.Prepend(owner))
                {
                    var error = await Assert.ThrowsAsync<DeviceException>(() => expired.WaitAsync(TimeSpan.FromSeconds(5)));
                    Assert.Equal(Failure.Timeout, error.Reason);
                }
                Assert.Equal(1, runner.ActiveBuses);
            }
            finally { pending.TrySetResult(1); }
            Assert.Equal(12, await runner.RunAsync("radio", _ => Task.FromResult(12), default).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(0, runner.ActiveBuses);
            Assert.Equal(0, unexpectedCalls);
        }
    }

    [Fact]
    public async Task RealSixSecondDeadlineLeavesIndependentBusAvailableAndStillProtectsLateWork()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(6));
        var entered = Signal();
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var first = runner.RunAsync("stuck", _ => { entered.SetResult(); return pending.Task; }, CancellationToken.None);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(6));
            var queued = runner.RunAsync("stuck", _ => Task.FromResult(11), CancellationToken.None);
            Assert.Equal(77, await runner.RunAsync("other", _ => Task.FromResult(77), CancellationToken.None));
            Assert.False(first.IsCompleted);
            var failure = await Assert.ThrowsAsync<DeviceException>(() => first.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Equal(Failure.Timeout, failure.Reason);
            Assert.True(clock.Elapsed >= TimeSpan.FromSeconds(5));
            var another = await Assert.ThrowsAsync<DeviceException>(() => queued.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.Equal(Failure.Timeout, another.Reason);
            Assert.Equal(1, runner.ActiveBuses);
        }
        finally { pending.TrySetResult(1); }
        Assert.Equal(12, await runner.RunAsync("stuck", _ => Task.FromResult(12), CancellationToken.None));
        Assert.Equal(0, runner.ActiveBuses);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BlockedCancellationDoesNotBlockCallerOrAllowEarlyHandoff(bool expire)
    {
        var deadlines = new FakeTimeProvider();
        var runner = new QueryRunner(TimeSpan.FromSeconds(expire ? 1 : 12), deadlines);
        using var session = new CancellationTokenSource();
        using var release = new ManualResetEventSlim();
        var entered = Signal();
        var canceling = Signal();
        var done = Signal();
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = runner.RunAsync("radio", token =>
        {
            // A native cancellation routine can still own a handle after the read itself returns.
            token.Register(() =>
            {
                canceling.TrySetResult();
                release.Wait(TimeSpan.FromSeconds(15));
                done.TrySetResult();
            });
            entered.TrySetResult();
            return pending.Task;
        }, session.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        if (expire) deadlines.Advance(TimeSpan.FromSeconds(1));
        var cancellation = expire ? Task.CompletedTask : session.CancelAsync();
        try
        {
            await canceling.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (expire)
            {
                var failure = await Assert.ThrowsAsync<DeviceException>(() => first.WaitAsync(TimeSpan.FromSeconds(3)));
                Assert.Equal(Failure.Timeout, DeviceErrors.From(failure));
            }
            else await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first.WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.Equal(9, await runner.RunAsync("other", _ => Task.FromResult(9), CancellationToken.None));
            pending.TrySetResult(10);
            var next = runner.RunAsync("radio", _ => Task.FromResult(done.Task.IsCompleted), CancellationToken.None);
            Assert.False(next.IsCompleted);
            Assert.Equal(1, runner.ActiveBuses);
            release.Set();
            Assert.True(await next);
            Assert.Equal(0, runner.ActiveBuses);
        }
        finally
        {
            release.Set();
            pending.TrySetResult(10);
            await cancellation;
            await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }
}
