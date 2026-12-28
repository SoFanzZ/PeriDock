using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

[Collection(nameof(BlockingWorkerFixtures))]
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanUndoManualMergeAfterRestartWithOnlyOneChannel(bool primaryPresent)
    {
        var cable = Receiver with { Key = new("cable", LinkKind.Cable) };
        var primary = new DeviceSettings("主通道", Paused: true, Low: 40);
        var secondary = new DeviceSettings("另一通道", Muted: true, Low: 15);
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(50))));
        var prefs = new Preferences();
        await using (var setup = new DeviceMonitor(new Inventory(Receiver, cable), [brand], prefs, clock))
        {
            await setup.RefreshAsync();
            setup.Configure(Receiver.Id, primary);
            setup.Configure(cable.Id, secondary);
            setup.Pin(Receiver.Id);
            setup.Merge(Receiver.Id, cable.Id);
            prefs = setup.Settings;
        }

        var inventory = new Inventory(primaryPresent ? Receiver : cable);
        await using var monitor = new DeviceMonitor(inventory, [brand], prefs, clock);
        await monitor.RefreshAsync();
        var joined = Assert.Single(monitor.Snapshot());
        Assert.Single(joined.Channels);
        Assert.Equal(1, joined.UndiscoveredChannels);
        Assert.True(joined.CanSplit);
        Assert.Equal(Receiver.Id, joined.Id);
        Assert.True(joined.Paused);
        monitor.Split(joined.Id);
        inventory.Items = [Receiver, cable];
        await monitor.RefreshAsync(true);
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        Assert.Equal(primary, Assert.Single(cards, c => c.Pinned).Options);
        Assert.Null(cards.Single(c => c.Id == Receiver.Id).Percent);
        Assert.Equal(secondary, Assert.Single(cards, c => !c.Pinned).Options);
        Assert.Equal(50, cards.Single(c => c.Id == cable.Id).Percent);

        await using var restarted = new DeviceMonitor(inventory, [brand], monitor.Settings, clock);
        await restarted.RefreshAsync();
        Assert.Equal(2, restarted.Snapshot().Count);
        Assert.All(restarted.Snapshot(), c => Assert.False(c.CanSplit));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmedSecondaryKeepsItsOwnPauseAndAliasWhenIncorrectMergeIsUndone(bool present)
    {
        var radio = Receiver with { ConfirmedIdentity = "secondary" };
        var cable = Receiver with { Key = new("cable", LinkKind.Cable) };
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(50))));
        var setup = new Preferences();
        await using (var monitor = new DeviceMonitor(new Inventory(radio, cable), [brand], setup, clock))
        {
            await monitor.RefreshAsync();
            var secondary = monitor.Snapshot().Single(x => x.Device.Id == radio.Id);
            monitor.Configure(secondary.Id, new("副设备", Paused: true));
            monitor.Merge(cable.Id, secondary.Id);
            setup = monitor.Settings;
        }
        var inventory = present ? new Inventory(cable, radio) : new Inventory(cable);
        await using var current = new DeviceMonitor(inventory, [brand], setup, clock);
        await current.RefreshAsync();
        current.Split(Assert.Single(current.Snapshot()).Id);
        inventory.Items = [radio, cable];
        await current.RefreshAsync(true);
        var restored = current.Snapshot().Single(c => c.Device.Id == radio.Id);
        Assert.Equal("副设备", restored.Title);
        Assert.True(restored.Paused);
        Assert.Null(restored.Percent);
    }

    [Fact]
    public async Task MissingConfirmedPrimaryRecoversItsOwnIdentityAfterUndo()
    {
        var radio = Receiver with { ConfirmedIdentity = "primary" };
        var cable = Receiver with { Key = new("cable", LinkKind.Cable) };
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(50))));
        var setup = new Preferences();
        await using (var monitor = new DeviceMonitor(new Inventory(radio, cable), [brand], setup, clock))
        {
            await monitor.RefreshAsync();
            string id = monitor.Snapshot().Single(x => x.Device.Id == radio.Id).Id;
            monitor.Configure(id, new("主设备", Paused: true));
            monitor.Pin(id);
            monitor.Merge(id, cable.Id);
            setup = monitor.Settings;
        }
        var inventory = new Inventory(cable);
        await using var current = new DeviceMonitor(inventory, [brand], setup, clock);
        await current.RefreshAsync();
        current.Split(Assert.Single(current.Snapshot()).Id);
        inventory.Items = [radio, cable];
        await current.RefreshAsync(true);
        var cards = current.Snapshot();
        var restored = Assert.Single(cards, c => c.Pinned);
        Assert.Equal("主设备", restored.Title);
        Assert.Equal(radio.Id, restored.Device.Id);
        Assert.True(restored.Paused);
        Assert.False(Assert.Single(cards, c => !c.Pinned).Paused);
    }

    [Fact]
    public async Task ResumingADeviceDoesNotReclaimAHandedOffBusOrUnpauseItsPeers()
    {
        var peer = Receiver with { Key = new("bridge", LinkKind.Receiver, 2) };
        var cable = Receiver with { Key = new("cable", LinkKind.Cable) };
        var calls = new System.Collections.Concurrent.ConcurrentBag<string>();
        var brand = new TestBrand((device, _) =>
        {
            calls.Add(device.Id);
            return Task.FromResult(Observation.Report(clock.Cell(45)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(Receiver, peer, cable), [brand], new(), clock);
        await monitor.RefreshAsync();
        monitor.Merge(Receiver.Id, cable.Id);
        monitor.Configure(peer.Id, new(Paused: true));
        // Binding retires both readings. Rediscover the actual driver interfaces
        // through normal I/O before asking the desktop to yield them.
        await monitor.RefreshAsync(true);
        Assert.Equal(2, DriverHandoff.Targets(monitor.Snapshot().Single(c => c.Id == Receiver.Id)).Length);
        Assert.True(await monitor.ReleaseBusAsync(Receiver.BusId));
        Assert.True(await monitor.ReleaseBusAsync(cable.BusId));
        calls.Clear();
        monitor.Configure(Receiver.Id, new(Paused: true));
        monitor.Configure(Receiver.Id, new(Paused: false));
        await monitor.RefreshAsync(true);
        Assert.Empty(calls);
        Assert.All(monitor.Snapshot().SelectMany(c => c.Channels), c => Assert.True(c.BusReleased));

        monitor.RestoreBus(cable.BusId);
        await monitor.RefreshAsync(true);
        Assert.Equal(cable.Id, Assert.Single(calls));
        var merged = monitor.Snapshot().Single(c => c.Id == Receiver.Id);
        Assert.Equal(cable.Id, merged.Active.Device.Id);
        Assert.Equal(Receiver.Id, Assert.Single(merged.Channels, c => c.BusReleased).Device.Id);
        calls.Clear();
        monitor.RestoreBus(Receiver.BusId);
        await monitor.RefreshAsync();
        Assert.Equal(Receiver.Id, Assert.Single(calls));
        Assert.True(monitor.Snapshot().Single(c => c.Id == peer.Id).Paused);
        Assert.DoesNotContain(monitor.Snapshot().SelectMany(c => c.Channels), c => c.BusReleased);
    }

    [Fact]
    public async Task SplittingConfirmedLinksRetainsOnePinnedAliasAndDoesNotResumePausedReads()
    {
        var radio = Receiver with { ConfirmedIdentity = "same-unit" };
        var cable = radio with { Key = new("cable", LinkKind.Cable) };
        int events = 0;
        var brand = new TestBrand((_, _) =>
        {
            Interlocked.Increment(ref events);
            return Task.FromResult(Observation.Report(clock.Cell(13)));
        });
        var inventory = new Inventory(radio, cable);
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        await monitor.RefreshAsync();
        var joined = Assert.Single(monitor.Snapshot());
        Assert.Equal(2, joined.Channels.Count);
        monitor.Pin(joined.Id);
        monitor.Configure(joined.Id, new(Alias: "工作鼠标", Paused: true, Muted: true, Low: 30));
        monitor.Split(joined.Id);
        await monitor.RefreshAsync(force: true);
        Assert.Equal(2, events);
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        Assert.All(cards, card =>
        {
            Assert.True(card.Paused);
            Assert.True(card.Options.Muted);
            Assert.Equal(30, card.Options.Low);
        });
        Assert.Equal("工作鼠标", Assert.Single(cards, card => card.Pinned).Title);
        Assert.Single(cards, card => card.Title == "工作鼠标");
        await using var restart = new DeviceMonitor(new Inventory(cable, radio), [brand], monitor.Settings, clock);
        await restart.RefreshAsync();
        Assert.Equal(2, events);
        Assert.Equal(2, restart.Snapshot().Count);
        Assert.Equal("工作鼠标", Assert.Single(restart.Snapshot(), card => card.Pinned).Title);
    }

    [Fact]
    public async Task ARemovalDuringDriverHandoffRetiresTheExactSessionEvenOnAnIdenticalPort()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inv = new Inventory(Receiver);
        var brand = new TestBrand(async (_, _) =>
        {
            entered.TrySetResult();
            await finish.Task;
            return Observation.Report(clock.Cell(44));
        });
        await using var monitor = new DeviceMonitor(inv, [brand], new(), clock);
        var poll = monitor.RefreshAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var before = Assert.Single(monitor.Snapshot()).Active;
        Assert.False(await monitor.ReleaseBusAsync("not-present"));
        var handoff = monitor.ReleaseBusAsync(Receiver.BusId);
        try
        {
            Assert.False(handoff.IsCompleted);
            inv.Remove(new(Receiver.BusId));
        }
        finally { finish.TrySetResult(); }
        Assert.False(await handoff);
        await poll;
        Assert.DoesNotContain(monitor.Snapshot().SelectMany(c => c.Channels), c => c.BusReleased);
        await monitor.RefreshAsync(true);
        var now = Assert.Single(monitor.Snapshot());
        Assert.Equal(44, now.Percent);
        Assert.Equal(before.Device.Key, now.Device.Key);
        Assert.False(before.SameConnection(now.Active));
        Assert.True(now.Active.SameConnection(Assert.Single(monitor.Snapshot()).Active));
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
    public async Task ReceiverLocksDrainOnlyAfterLastLateWorkAndAllWaiters()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(5));
        using var parent = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = runner.RunAsync("one", _ => { entered.SetResult(); return pending.Task; }, parent.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var queued = runner.RunAsync("one", _ => Task.FromResult(42), CancellationToken.None);
        await parent.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal(1, runner.ActiveBuses);
        Assert.False(queued.IsCompleted);
        pending.SetResult(7);
        Assert.Equal(42, await queued);
        Assert.Equal(0, runner.ActiveBuses);
        await Task.WhenAll(Enumerable.Range(0, 256).Select(i =>
            runner.RunAsync(i.ToString(System.Globalization.CultureInfo.InvariantCulture), _ => Task.FromResult(73), CancellationToken.None)));
        Assert.Equal(0, runner.ActiveBuses);
    }

    [Fact]
    public async Task CancelingAWaiterCannotReleaseAnOccupiedReceiver()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(10));
        var held = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = runner.RunAsync("radio", _ => { started.SetResult(); return held.Task; }, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var stop = new CancellationTokenSource();
        int attempts = 0;
        var waiting = runner.RunAsync("radio", _ => Task.FromResult(Interlocked.Increment(ref attempts)), stop.Token);
        var after = runner.RunAsync("radio", _ => Task.FromResult(Interlocked.Increment(ref attempts)), CancellationToken.None);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(0, attempts);
        Assert.False(after.IsCompleted);
        Assert.Equal(1, runner.ActiveBuses);
        held.SetResult(7);
        Assert.Equal(7, await owner);
        Assert.Equal(1, await after);
        Assert.Equal(1, attempts);
        Assert.Equal(0, runner.ActiveBuses);
    }

    [Fact]
    public async Task ParentCancellationStopsQueuedIoBeforeLinkedTokenCallbacksFinish()
    {
        var runner = new QueryRunner(TimeSpan.FromSeconds(10));
        using var session = new CancellationTokenSource();
        using var drained = new ManualResetEventSlim();
        var held = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var enteringCancel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int writes = 0;
        var first = runner.RunAsync("bus", _ => held.Task, CancellationToken.None);
        var second = runner.RunAsync("bus", _ => Task.FromResult(Interlocked.Increment(ref writes)), session.Token);
        // CancelAsync marks the session canceled immediately but runs registered callbacks in the background.
        using var blockPropagation = session.Token.Register(() =>
        {
            enteringCancel.SetResult();
            drained.Wait(TimeSpan.FromSeconds(8));
        });
        var cancellation = session.CancelAsync();
        try
        {
            await enteringCancel.Task.WaitAsync(TimeSpan.FromSeconds(3));
            held.SetResult(true);
            await first;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second.WaitAsync(TimeSpan.FromSeconds(4)));
            Assert.Equal(0, writes);
        }
        finally
        {
            drained.Set();
            await cancellation;
        }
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
            await adapter.FirstClosed.Task.WaitAsync(TimeSpan.FromSeconds(3));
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
        public TaskCompletionSource FirstClosed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
            return ValueTask.FromResult<IAsyncDisposable?>(new Lease(() => { Interlocked.Increment(ref Closed); FirstClosed.TrySetResult(); }));
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
