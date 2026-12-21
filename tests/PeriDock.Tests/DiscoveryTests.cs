using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DiscoveryTests
{
    private sealed class SlowDiscovery : IDiscovery
    {
        public int Calls;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public event Action? Changed { add { } remove { } }

        public async Task<ScanResult> ScanAsync(CancellationToken token)
        {
            if (Interlocked.Increment(ref Calls) == 1)
            {
                Started.TrySetResult();
                await Finish.Task.WaitAsync(token);
            }
            return new ScanResult([]);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task WatcherBurstsKeepOneTrailingScanAndPreserveAnExplicitRefresh()
    {
        var inventory = new SlowDiscovery();
        await using var monitor = new DeviceMonitor(inventory, [], new(), new Clock());
        var first = monitor.RefreshAsync();
        await inventory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var events = Enumerable.Range(0, 256).Select(_ => monitor.RefreshAsync()).ToArray();
        var manual = monitor.RefreshAsync(force: true);
        inventory.Finish.SetResult();
        await Task.WhenAll([first, .. events, manual]).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(3, inventory.Calls);
        await monitor.RefreshAsync();
        Assert.Equal(4, inventory.Calls);
    }

    [Fact]
    public async Task PauseCancelsTheCurrentScanAndInvalidatesTheQueuedRefresh()
    {
        var inventory = new SlowDiscovery();
        await using var monitor = new DeviceMonitor(inventory, [], new(), new Clock());
        var running = monitor.RefreshAsync();
        await inventory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var queued = monitor.RefreshAsync();
        monitor.Suspend();
        await Task.WhenAll(running, queued).WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(1, inventory.Calls);
        await monitor.ResumeAsync();
        Assert.Equal(2, inventory.Calls);
    }
}
