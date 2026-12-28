using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DiscoveryTests
{
    internal sealed class SlowDiscovery : IDiscovery
    {
        public int Calls;
        public bool DelayCancellation { get; init; }
        public int Releases { get; private set; }
        public Endpoint[] Items { get; init; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public event Action? Changed { add { } remove { } }
        public event Action<DeviceRemoval>? Removed;
        public void Remove(DeviceRemoval device) => Removed?.Invoke(device);

        public async Task<ScanResult> ScanAsync(CancellationToken token)
        {
            if (Interlocked.Increment(ref Calls) == 1)
            {
                Started.TrySetResult();
                await Finish.Task.WaitAsync(DelayCancellation ? CancellationToken.None : token);
            }
            return new ScanResult(Items);
        }

        public ValueTask DisposeAsync()
        {
            Releases++;
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task ShutdownCannotDisposeDiscoveryUntilTheNativeCallReturns()
    {
        var inventory = new SlowDiscovery { DelayCancellation = true };
        await using var monitor = new DeviceMonitor(inventory, [], new(), new Clock());
        var scan = monitor.RefreshAsync();
        await inventory.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var shutdown = monitor.DisposeAsync().AsTask();
        try
        {
            Assert.False(shutdown.IsCompleted);
            Assert.Equal(0, inventory.Releases);
        }
        finally { inventory.Finish.TrySetResult(); }
        Assert.False((await scan.WaitAsync(TimeSpan.FromSeconds(3))).Completed);
        await shutdown.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, inventory.Releases);
        Assert.Empty(monitor.Snapshot());
    }

    [Fact]
    public async Task RemovalDuringDiscoveryDiscardsOnlyThatResultAndAllowsTheNextScan()
    {
        var clock = new Clock();
        var first = new Endpoint(new("first", LinkKind.BluetoothLE), "fixture", DeviceKind.Mouse, LinkState.Online);
        var other = first with { Key = new("other", LinkKind.BluetoothLE) };
        var inventory = new SlowDiscovery { Items = [first, other] };
        int reads = 0;
        var brand = new TestBrand((device, _) =>
        {
            if (device.BusId == first.BusId) Interlocked.Increment(ref reads);
            return Task.FromResult(Observation.Report(clock.Cell(62)));
        });
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        var scanning = monitor.RefreshAsync();
        await inventory.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        inventory.Remove(new(first.BusId));
        inventory.Finish.SetResult();
        await scanning;
        Assert.Equal(0, reads);
        Assert.Equal(other.Id, Assert.Single(monitor.Snapshot()).Id);
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        Assert.Equal(2, monitor.Snapshot().Count);
    }

    [Fact]
    public async Task AQuickReplugInvalidatesOnlyTheRemovedInterfaceEvenIfItsPathIsReused()
    {
        var clock = new Clock();
        var pipe = new HidInterface("pipe", 1, 1, 1, 2, 0xffff, 1, 1, 1, 0);
        var first = new Endpoint(new("radio", LinkKind.Receiver, 1), "fixture",
            DeviceKind.Mouse, LinkState.Unknown, Interfaces: [pipe], PreviewProtocol: true);
        var other = first with { Key = new("other", LinkKind.Receiver, 1),
            Interfaces = [pipe with { HandleKey = "otherpipe" }], PreviewProtocol = false };
        var inventory = new Inventory(first, other);
        int monitored = 0;
        var brand = new TestBrand((device, _) =>
        {
            if (device.Id == first.Id) Interlocked.Increment(ref monitored);
            return Task.FromResult(Observation.Report(clock.Cell(device.Id == first.Id ? 5 : 42)));
        });
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(first.Id, true);
        await monitor.RefreshAsync(true);
        Assert.Equal(5, DeviceLayout.TrayCard(monitor.Snapshot())?.Percent);
        inventory.Remove(new("pipe", IsHidCollection: true));
        var lost = monitor.Snapshot().Single(c => c.Id == first.Id);
        Assert.False(lost.Active.PreviewEnabled);
        Assert.Null(lost.Percent);
        Assert.Equal(5, Assert.Single(lost.Active.Last).Value.Percent);
        Assert.Equal(42, DeviceLayout.TrayCard(monitor.Snapshot())?.Percent);
        var alerts = new Notifications();
        monitor.ReviewReminders(alerts);
        Assert.Empty(alerts.Sent);
        await monitor.RefreshAsync(true);
        Assert.Equal(Failure.PreviewDisabled, monitor.Snapshot().Single(c => c.Id == first.Id).Active.Error);
        Assert.Equal(1, monitored);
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
