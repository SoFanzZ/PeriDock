using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed class DiscoveryIsolationTests
{
    private static readonly Endpoint Usb = new(new("sample", LinkKind.Receiver), "fixture",
        DeviceKind.Mouse, LinkState.Unknown);

    private static async Task<IReadOnlyList<Endpoint>> PairedAsync(bool le, Task<LevelSnapshot> pending,
        Dictionary<string, string> paths, CancellationToken ct)
    {
        var levels = await pending.WaitAsync(ct);
        var peer = new Endpoint(new("peer", le ? LinkKind.BluetoothLE : LinkKind.Bluetooth), "fixture",
            DeviceKind.Keyboard, LinkState.Online, SystemPercent: levels.Items.Count == 0 ? null : levels.Items[0].Value,
            DiscoveryError: levels.Error);
        paths.Add(peer.Id, "test-only");
        return [peer];
    }

    private static Task<IReadOnlyList<Endpoint>> ConnectedAsync(Dictionary<string, string> paths, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        paths.Add("hid", "new");
        return Task.FromResult<IReadOnlyList<Endpoint>>([Usb]);
    }

    [Fact]
    public async Task ReconnectSnapshotReadsOnlyRequestedBluetoothFamiliesWithoutPublishingPaths()
    {
        int propertyReads = 0, hidReads = 0;
        var sources = new InventorySources
        {
            Hid = (paths, token) => { hidReads++; return ConnectedAsync(paths, token); },
            Bluetooth = PairedAsync,
            Levels = _ =>
            {
                propertyReads++;
                return Task.FromResult<IReadOnlyList<BluetoothInventory.Node>>([new(null, null, 55)]);
            }
        };
        await using var inventory = new WindowsDiscovery(sources, TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(3));
        var snapshot = (IBluetoothPropertySnapshot)inventory;
        var le = Assert.Single(await snapshot.ReadBluetoothPropertiesAsync(false, true, default));
        Assert.Equal(LinkKind.BluetoothLE, le.Link);
        Assert.Equal(55, le.SystemPercent);
        Assert.Throws<DeviceException>(() => inventory.ResolveBluetooth(le.Id));
        Assert.Equal(2, (await snapshot.ReadBluetoothPropertiesAsync(true, true, default)).Count);
        Assert.Empty(await snapshot.ReadBluetoothPropertiesAsync(false, false, default));
        Assert.Equal(2, propertyReads);
        Assert.Equal(0, hidReads);
    }

    [Fact]
    public async Task AStuckPropertyReadDoesNotHideEitherBluetoothTransport()
    {
        int calls = 0;
        var deadlines = new FakeTimeProvider();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new TaskCompletionSource<IReadOnlyList<BluetoothInventory.Node>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sources = new InventorySources
        {
            Hid = ConnectedAsync, Bluetooth = PairedAsync,
            Levels = _ =>
            {
                if (Interlocked.Increment(ref calls) != 1)
                    return Task.FromResult<IReadOnlyList<BluetoothInventory.Node>>([new(null, null, 55)]);
                started.TrySetResult();
                return held.Task;
            }
        };
        await using var inventory = new WindowsDiscovery(sources, TimeSpan.FromSeconds(6), TimeSpan.FromMilliseconds(600), deadlines);
        try
        {
            for (var round = 0; round < 2; round++)
            {
                var reading = inventory.ScanAsync(CancellationToken.None);
                await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                deadlines.Advance(TimeSpan.FromMilliseconds(599));
                Assert.False(reading.IsCompleted);
                deadlines.Advance(TimeSpan.FromMilliseconds(1));
                var scan = await reading.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(3, scan.Endpoints.Count);
                Assert.Equal(Failure.None, scan.UsbError);
                Assert.All(scan.Endpoints.Where(d => d.IsBluetooth), d =>
                {
                    Assert.Equal(LinkState.Online, d.Connection);
                    Assert.Equal(Failure.Timeout, d.DiscoveryError);
                    Assert.Null(d.SystemPercent);
                    Assert.Equal("test-only", inventory.ResolveBluetooth(d.Id));
                });
            }
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally { held.TrySetResult([]); }
        var next = await inventory.ScanAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(next.Endpoints.Where(d => d.IsBluetooth), d => Assert.Equal(55, d.SystemPercent));
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task CancelledHidWorkRetainsItsLaneButNeverPublishesLatePaths()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        var sources = new InventorySources
        {
            Levels = _ => Task.FromResult<IReadOnlyList<BluetoothInventory.Node>>([]),
            Bluetooth = PairedAsync,
            Hid = async (paths, ct) =>
            {
                if (Interlocked.Increment(ref calls) > 1) return await ConnectedAsync(paths, ct);
                entered.SetResult();
                await held.Task;
                paths.Add("obsolete", "old");
                return [Usb];
            }
        };
        await using var inventory = new WindowsDiscovery(sources, TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(500));
        using var cancel = new CancellationTokenSource();
        try
        {
            var first = inventory.ScanAsync(cancel.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await cancel.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            var partial = await inventory.ScanAsync(CancellationToken.None);
            Assert.Equal(Failure.Timeout, partial.UsbError);
            Assert.Equal(2, partial.Endpoints.Count);
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally { held.TrySetResult(); }
        var restored = await inventory.ScanAsync(CancellationToken.None);
        Assert.True(restored.Complete);
        Assert.Contains(Usb, restored.Endpoints);
        Assert.Equal("new", inventory.ResolveHid("hid"));
        Assert.Equal(Failure.Disconnected, Assert.Throws<DeviceException>(() => inventory.ResolveHid("obsolete")).Reason);
    }

    [Fact]
    public async Task DeniedClassicRadioDoesNotDiscardBleOrUsbResults()
    {
        var sources = new InventorySources
        {
            Levels = _ => Task.FromResult<IReadOnlyList<BluetoothInventory.Node>>([]), Hid = ConnectedAsync,
            Bluetooth = (le, levels, paths, token) => le
                ? PairedAsync(true, levels, paths, token) : throw new UnauthorizedAccessException()
        };
        await using var inventory = new WindowsDiscovery(sources, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(2));
        var scan = await inventory.ScanAsync(CancellationToken.None);
        Assert.False(scan.Complete);
        Assert.Equal(Failure.AccessDenied, scan.BluetoothError);
        Assert.Equal(Failure.None, scan.LowEnergyError);
        Assert.Equal(Failure.None, scan.UsbError);
        Assert.Equal(2, scan.Endpoints.Count);
        Assert.Contains(Usb, scan.Endpoints);
    }
}
