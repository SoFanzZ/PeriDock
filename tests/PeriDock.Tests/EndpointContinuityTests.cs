using PeriDock.Application;
using PeriDock.Application.DeviceEngine;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class EndpointContinuityTests
{
    private static readonly Endpoint Cable = new(new("fixture", LinkKind.Cable), "mouse",
        DeviceKind.Mouse, LinkState.Online, Interfaces: [new("port", 1, 2, 3, 1, 1, 1, 0, 0, 0)])
        { ContainerHint = "first" };

    [Fact]
    public void EveryTransportAndOwnershipChangeRetiresTheSession()
    {
        Endpoint[] changes =
        [
            Cable with { ContainerHint = "second" }, Cable with { Kind = DeviceKind.Keyboard },
            Cable with { Method = BatteryMethod.PassiveReport }, Cable with { PollSensitive = true },
            Cable with { UsbProperty = UsbBatteryProperty.Conflicting }, Cable with { Vendor = Vendor.Atk },
            Cable with { DiscoveryError = Failure.InvalidReport }, Cable with { RadioHint = "different" }
        ];
        foreach (var next in changes)
        {
            var transition = EndpointTransition.Compare(Cable, next, true, false, true);
            Assert.True(transition.EndSession && transition.RevokeTrial, next.ToString());
        }
        var fresh = Cable with { Interfaces = [Cable.Interfaces![0] with { }] };
        Assert.False(EndpointTransition.Compare(Cable, fresh, true, true, true).EndSession);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ContradictoryDiscoveryCannotSelectTheFirstResultOrDropAnUnrelatedPeer(bool reverse)
    {
        var clock = new Clock();
        var inventory = new Inventory(Cable);
        var peer = new Endpoint(new("bt", LinkKind.BluetoothLE), "other", DeviceKind.Keyboard, LinkState.Online);
        int reads = 0;
        var adapter = new TestBrand((device, _) =>
        {
            if (!device.IsBluetooth) Interlocked.Increment(ref reads);
            return Task.FromResult(Observation.Report(clock.Cell(device.IsBluetooth ? 81 : reads * 10)));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.Equal(10, Assert.Single(monitor.Snapshot()).Percent);
        var other = Cable with { ContainerHint = "second" };
        inventory.Items = reverse ? [other, peer, Cable, other] : [Cable, peer, other, Cable];
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        Assert.Equal(Failure.InvalidReport, monitor.UsbError);
        Assert.Equal(Failure.None, monitor.BluetoothError);
        Assert.Null(monitor.Snapshot().Single(c => !c.Device.IsBluetooth).Percent);
        Assert.Equal(81, monitor.Snapshot().Single(c => c.Device.IsBluetooth).Percent);
        inventory.Items = [other, other with { Interfaces = [other.Interfaces![0] with { }] }];
        await monitor.RefreshAsync();
        Assert.Equal(Failure.None, monitor.UsbError);
        Assert.Equal(20, monitor.Snapshot().Single(c => !c.Device.IsBluetooth).Percent);
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task ContainerReplacementCancelsAnOutstandingReadAndIgnoresItsLateAnswer()
    {
        var clock = new Clock();
        var inventory = new Inventory(Cable);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new TestBrand((device, _) =>
        {
            if (device.ContainerHint == "second") return Task.FromResult(Observation.Report(clock.Cell(79)));
            started.TrySetResult();
            return late.Task;
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        var pending = monitor.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        inventory.Items = [Cable with { ContainerHint = "second" }];
        var next = monitor.RefreshAsync();
        try { await pending.WaitAsync(TimeSpan.FromSeconds(2)); }
        finally { late.TrySetResult(Observation.Report(clock.Cell(9))); }
        await next.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(79, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData(LinkKind.Bluetooth, 3)]
    [InlineData(LinkKind.BluetoothLE, 8)]
    [InlineData(LinkKind.Receiver, 9)]
    [InlineData(LinkKind.GamepadWireless, 256)]
    public void ACollisionPreservesEveryOtherSourceAndBothInventorySizes(LinkKind link, int size)
    {
        var items = Enumerable.Range(1, size).Select(i => Cable with { Key = new($"key{i}", link) }).ToArray();
        var scan = new ScanResult(items);
        Assert.Same(scan, DiscoveryBatch.Normalize(scan));
        var collision = items[^1] with { SystemPercent = 3 };
        var partial = DiscoveryBatch.Normalize(scan with { Endpoints = [.. items, collision, items[^1]] });
        Assert.Equal(items[..^1], partial.Endpoints);
        Assert.Equal(Failure.InvalidReport, partial.ErrorFor(link));
        if (link != LinkKind.Bluetooth) Assert.Equal(Failure.None, partial.ErrorFor(LinkKind.Bluetooth));
        if (link != LinkKind.BluetoothLE) Assert.Equal(Failure.None, partial.ErrorFor(LinkKind.BluetoothLE));
        Assert.Same(partial, DiscoveryBatch.Normalize(partial));
    }

    [Fact]
    public void AnExistingPlatformErrorIsNeverOverwrittenByAConflict()
    {
        var scan = new ScanResult([Cable, Cable with { SystemCharging = true }], UsbError: Failure.Timeout);
        var partial = DiscoveryBatch.Normalize(scan);
        Assert.Empty(partial.Endpoints);
        Assert.Equal(Failure.Timeout, partial.UsbError);
    }

    [Fact]
    public async Task ConflictingOwnerCannotFallThroughToAnExtension()
    {
        var unsafeCable = Cable with { UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting };
        int calls = 0;
        var adapter = new TestBrand((_, _) =>
        {
            calls++;
            return Task.FromResult(Observation.Fault(Failure.Unavailable));
        });
        await using var monitor = new DeviceMonitor(new Inventory(unsafeCable), [adapter], new(), new Clock());
        await monitor.RefreshAsync(true);
        Assert.Equal(0, calls);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }
}
