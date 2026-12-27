using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class LifecycleTests
{
    private static readonly Endpoint Mouse = new(new("m", LinkKind.Receiver, 1), "测试", DeviceKind.Mouse, LinkState.Unknown);
    private static readonly Endpoint Headset = new(new("bt", LinkKind.Bluetooth), "测试", DeviceKind.Headset, LinkState.Online);
    private readonly Clock clock = new();

    [Fact]
    public void WakeDoesNotResumeWhileScreenLockedOrPaused()
    {
        var gate = new MonitoringGate();
        Assert.True(gate.Set(PauseCause.ScreenLock, true));
        Assert.False(gate.Set(PauseCause.Sleep, true));
        Assert.False(gate.Set(PauseCause.Sleep, false));
        Assert.True(gate.Paused);
        Assert.False(gate.Set(PauseCause.User, true));
        Assert.False(gate.Set(PauseCause.ScreenLock, false));
        Assert.True(gate.Manual);
        Assert.True(gate.Set(PauseCause.User, false));
        Assert.False(gate.Set(PauseCause.User, false));
        Assert.False(gate.Paused);
    }

    private sealed class BrokenSink : INotifications
    {
        public bool MayInterrupt => true;
        public bool TryNotify(Alert alert) => throw new UnauthorizedAccessException();
    }

    [Fact]
    public async Task BrokenNotificationSinkCannotCrashMonitoringOrConsumeAlert()
    {
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(6))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], new(), clock);
        var output = new Notifications();
        var faults = new List<Failure>();
        monitor.Fault += faults.Add;
        await monitor.RefreshAsync();
        monitor.ReviewReminders(new BrokenSink());
        Assert.Equal(Failure.AccessDenied, Assert.Single(faults));
        Assert.Empty(monitor.Settings.Alerts);
        Assert.Equal(6, Assert.Single(monitor.Snapshot()).Percent);
        monitor.ReviewReminders(output);
        Assert.Single(output.Sent);
    }

    [Fact]
    public async Task SnoozeWaitsForExpiryAndCurrentEvidence()
    {
        var output = new Notifications();
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(7))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [brand], new(), clock);
        await monitor.RefreshAsync();
        monitor.ReviewReminders(output);
        Assert.Single(output.Sent);
        monitor.Snooze(Mouse.Id, TimeSpan.FromHours(1));
        clock.Advance(30);
        await monitor.RefreshAsync();
        monitor.ReviewReminders(output);
        clock.Advance(31);
        monitor.ReviewReminders(output);
        Assert.Single(output.Sent);
        await monitor.RefreshAsync();
        monitor.ReviewReminders(output);
        monitor.ReviewReminders(output);
        Assert.Equal(2, output.Sent.Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => monitor.Snooze(Mouse.Id, TimeSpan.Zero));
    }

    private sealed class FailingMatch : IDeviceAdapter
    {
        public string Protocol => "test-only";
        public bool Matches(Endpoint endpoint) => endpoint.IsBluetooth ? false : throw new UnauthorizedAccessException();
        public Capability Capabilities(Endpoint endpoint) => Capability.None;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken ct) => throw new InvalidOperationException();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task BrokenAdapterMatchIsLocalToOneChannel()
    {
        var normal = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(67))));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse, Headset), [new FailingMatch(), normal], new(), clock);
        await monitor.RefreshAsync();
        var cards = monitor.Snapshot();
        Assert.Equal(Failure.AccessDenied, cards.Single(c => c.Id == Mouse.Id).Active.Error);
        Assert.Equal(67, cards.Single(c => c.Id == Headset.Id).Percent);
        Assert.Equal(Failure.None, monitor.BluetoothError);
    }

    [Fact]
    public async Task RefreshedPropertySupersedesAnInflightSnapshot()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inventory = new Inventory(Headset with { SystemPercent = 20 });
        var brand = new TestBrand(async (endpoint, token) =>
        {
            if (endpoint.SystemPercent == 20)
            {
                started.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return Observation.Report(clock.Cell(endpoint.SystemPercent, source: Origin.Windows));
        });
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        var read = monitor.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        inventory.Items = [Headset with { SystemPercent = 54 }];
        await monitor.RefreshAsync();
        await read;
        Assert.Equal(54, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public void EnumerationFailureDoesNotMarkOtherRadiosAsFailed()
    {
        var scan = new ScanResult([Headset], Failure.None, Failure.None, Failure.Timeout);
        Assert.False(scan.Complete);
        Assert.Equal(Failure.Timeout, scan.ErrorFor(LinkKind.BluetoothLE));
        Assert.Equal(Failure.None, scan.ErrorFor(LinkKind.Bluetooth));
        Assert.Equal(Failure.None, scan.ErrorFor(LinkKind.Receiver));
        Assert.Equal(Failure.Timeout, scan.CombinedBluetoothError);
    }

    [Fact]
    public async Task CandidateRequiresApprovalPerConnectionEvenAfterManualRefreshOrMerge()
    {
        var first = Mouse with { PreviewProtocol = true };
        var second = first with { Key = new("second", LinkKind.Cable) };
        var inventory = new Inventory(first, second);
        var reads = new List<string>();
        var brand = new TestBrand((ep, _) =>
        {
            lock (reads) reads.Add(ep.Id);
            return Task.FromResult(Observation.Report(clock.Cell(51)));
        });
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.All(monitor.Snapshot(), card => Assert.Equal(Failure.PreviewDisabled, card.Active.Error));
        Assert.Empty(reads);
        monitor.SetPreview(first.Id, true);
        monitor.Merge(first.Id, second.Id);
        await monitor.RefreshAsync(true);
        Assert.Equal(first.Id, Assert.Single(reads));
        Assert.Equal(51, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [second];
        await monitor.RefreshAsync();
        var removed = Assert.Single(monitor.Snapshot()).Channels.Single(c => c.Device.Id == first.Id);
        Assert.False(removed.Discovered || removed.PreviewEnabled);
        inventory.Items = [first, second];
        await monitor.RefreshAsync(true);
        Assert.All(Assert.Single(monitor.Snapshot()).Channels, c => Assert.True(c.Discovered));
        Assert.Single(reads);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task HidWatcherFailureRevokesOnlyExperimentalSessionsAndRejectsLateData()
    {
        int calls = 0;
        var candidate = Mouse with { PreviewProtocol = true };
        var known = Mouse with { Key = new("known", LinkKind.Receiver) };
        var pending = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var starting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var brand = new TestBrand((endpoint, _) =>
        {
            if (endpoint == known) return Task.FromResult(Observation.Report(clock.Cell(40)));
            Interlocked.Increment(ref calls);
            starting.TrySetResult();
            return pending.Task;
        });
        await using var monitor = new DeviceMonitor(new Inventory(candidate, known), [brand], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(candidate.Id, true);
        var force = monitor.RefreshAsync(true);
        await starting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        monitor.RevokePreviews();
        await force.WaitAsync(TimeSpan.FromSeconds(5));
        pending.SetResult(Observation.Report(clock.Cell(7)));
        await monitor.RefreshAsync(true);
        Assert.Equal(1, calls);
        var stopped = monitor.Snapshot().Single(c => c.Id == candidate.Id);
        Assert.False(stopped.Active.PreviewEnabled);
        Assert.Equal(Failure.PreviewDisabled, stopped.Active.Error);
        Assert.Equal(PreviewStop.Watcher, stopped.Active.InterruptedBy);
        Assert.Null(stopped.Percent);
        Assert.Equal(40, monitor.Snapshot().Single(c => c.Id == known.Id).Percent);
    }

    [Theory]
    [InlineData(PauseCause.ScreenLock, PreviewStop.ScreenLock)]
    [InlineData(PauseCause.Sleep, PreviewStop.Sleep)]
    [InlineData(PauseCause.User, PreviewStop.Pause)]
    public async Task AWatcherGapRevokesUnverifiedProtocolAccess(PauseCause cause, PreviewStop expected)
    {
        int calls = 0;
        var candidate = Mouse with { PreviewProtocol = true };
        var brand = new TestBrand((_, _) =>
        {
            calls++;
            return Task.FromResult(Observation.Report(clock.Cell(33)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(candidate), [brand], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(candidate.Id, true);
        await monitor.RefreshAsync(true);
        Assert.Equal(1, calls);
        monitor.Suspend(cause);
        monitor.SetPreview(candidate.Id, true);
        await monitor.ResumeAsync();
        Assert.Equal(1, calls);
        Assert.Equal(Failure.PreviewDisabled, Assert.Single(monitor.Snapshot()).Active.Error);
        Assert.Equal(expected, Assert.Single(monitor.Snapshot()).Active.InterruptedBy);
        monitor.SetPreview(candidate.Id, true);
        await monitor.RefreshAsync(true);
        Assert.Equal(PreviewStop.None, Assert.Single(monitor.Snapshot()).Active.InterruptedBy);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task InactiveUsbSessionsAreBoundedWithoutLosingManagedCards()
    {
        var inventory = new Inventory(Mouse);
        await using var monitor = new DeviceMonitor(inventory, [], new(), clock);
        await monitor.RefreshAsync();
        monitor.Configure(Mouse.Id, new(Alias: "保留"));
        for (int i = 0; i < 200; i++)
        {
            inventory.Items = [Mouse with { Key = new($"transient-{i}", LinkKind.Usb) }];
            clock.Advance();
            await monitor.RefreshAsync();
        }
        Assert.Equal(66, monitor.Snapshot().Count);
        Assert.Contains(monitor.Snapshot(), x => x.Title == "保留");
        Assert.Contains(monitor.Snapshot(), x => x.Device.BusId == "transient-199");
    }

    [Fact]
    public async Task RepeatedSyntheticDisconnectionsKeepOneChannelAndNeverReviveStaleReadings()
    {
        int reads = 0;
        var inventory = new Inventory(Mouse);
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(++reads % 60 + 30))));
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        for (int cycle = 0; cycle < 1000; cycle++)
        {
            clock.Advance();
            inventory.Items = [Mouse];
            await monitor.RefreshAsync();
            Assert.Equal((cycle + 1) % 60 + 30, Assert.Single(monitor.Snapshot()).Percent);
            inventory.Items = [];
            await monitor.RefreshAsync();
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
            Assert.Null(DeviceLayout.TrayCard(monitor.Snapshot()));
        }
        Assert.Single(monitor.Settings.Last);
        Assert.Equal(1000, reads);
    }
}
