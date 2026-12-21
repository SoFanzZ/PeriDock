using PeriDock.Application;
using PeriDock.Core;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Discovery;

public sealed class WindowsDiscovery : IDiscovery
{
    private readonly InventorySources sources;
    private readonly QueryRunner scanRunner;
    private readonly QueryRunner propertyRunner;
    private readonly List<DeviceWatcher> watchers = [];
    private volatile Dictionary<string, string> hidPaths = new();
    private volatile Dictionary<string, string> bluetoothPaths = new();
    private volatile bool disposed;
    public event Action? Changed;

    public WindowsDiscovery() : this(new(), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(3)) { }

    internal WindowsDiscovery(InventorySources sources, TimeSpan timeout, TimeSpan propertyTimeout)
    {
        this.sources = sources;
        scanRunner = new QueryRunner(timeout);
        propertyRunner = new QueryRunner(propertyTimeout);
    }

    internal string ResolveBluetooth(string key) => bluetoothPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);
    internal string ResolveHid(string key) => hidPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);

    public bool StartWatching()
    {
        if (disposed || watchers.Count > 0) return false;
        bool complete = true;
        foreach (bool le in new[] { false, true })
        {
            try
            {
                Watch(DeviceInformation.CreateWatcher(BluetoothInventory.Selector(le),
                    BluetoothInventory.Properties, DeviceInformationKind.AssociationEndpoint));
            }
            catch (Exception) { complete = false; }
        }
        try
        {
            NativeDevices.HidD_GetHidGuid(out var hid);
            Watch(DeviceInformation.CreateWatcher($"System.Devices.InterfaceClassGuid:=\"{{{hid}}}\"",
                [], DeviceInformationKind.DeviceInterface));
        }
        catch (Exception) { complete = false; }
        return complete;
    }

    private void Watch(DeviceWatcher watcher)
    {
        watchers.Add(watcher);
        watcher.Added += Added;
        watcher.Removed += Updated;
        watcher.Updated += Updated;
        watcher.Start();
    }

    private void Added(DeviceWatcher watcher, DeviceInformation _)
    {
        if (!disposed && watcher.Status == DeviceWatcherStatus.EnumerationCompleted) Changed?.Invoke();
    }

    private void Updated(DeviceWatcher watcher, DeviceInformationUpdate _)
    {
        if (!disposed && watcher.Status == DeviceWatcherStatus.EnumerationCompleted) Changed?.Invoke();
    }

    public void StopWatching()
    {
        foreach (var watcher in watchers)
        {
            watcher.Added -= Added;
            watcher.Removed -= Updated;
            watcher.Updated -= Updated;
            try
            {
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    watcher.Stop();
            }
            catch (Exception) { /* A disappearing radio may already have aborted the watcher. */ }
        }
        watchers.Clear();
    }

    public async Task<ScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var levels = ReadPropertiesAsync(cancellationToken);
        var usb = CollectAsync("hid", sources.Hid, cancellationToken);
        var classic = CollectAsync("classic", (paths, ct) => sources.Bluetooth(false, levels, paths, ct), cancellationToken);
        var le = CollectAsync("ble", (paths, ct) => sources.Bluetooth(true, levels, paths, ct), cancellationToken);
        await Task.WhenAll(usb, classic, le).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var a = await classic.ConfigureAwait(false);
        var b = await le.ConfigureAwait(false);
        var c = await usb.ConfigureAwait(false);
        bluetoothPaths = a.Paths.Concat(b.Paths).ToDictionary();
        hidPaths = c.Paths;
        return new ScanResult([.. a.Items, .. b.Items, .. c.Items], a.Error, c.Error, b.Error);
    }

    // A blocked PnP property provider must not hide paired devices or prevent independent GATT reads.
    private async Task<LevelSnapshot> ReadPropertiesAsync(CancellationToken token)
    {
        try
        {
            var nodes = await propertyRunner.RunAsync("levels", sources.Levels, token).ConfigureAwait(false);
            return new(nodes, Failure.None);
        }
        catch (Exception ex) { return new([], DeviceErrors.From(ex)); }
    }

    private sealed record Section(IReadOnlyList<Endpoint> Items, Dictionary<string, string> Paths, Failure Error);

    // Each source owns its path table. Timed-out native work cannot mutate the published dictionaries.
    private async Task<Section> CollectAsync(string source,
        Func<Dictionary<string, string>, CancellationToken, Task<IReadOnlyList<Endpoint>>> enumerate, CancellationToken token)
    {
        var paths = new Dictionary<string, string>();
        try
        {
            // The lane stays occupied until the real invocation finishes, including non-cancelable calls.
            var items = await scanRunner.RunAsync(source, ct => enumerate(paths, ct), token).ConfigureAwait(false);
            return new(items, paths, Failure.None);
        }
        catch (Exception ex) { return new([], [], DeviceErrors.From(ex)); }
    }

    public ValueTask DisposeAsync()
    {
        disposed = true;
        StopWatching();
        return ValueTask.CompletedTask;
    }
}
