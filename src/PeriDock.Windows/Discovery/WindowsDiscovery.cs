using PeriDock.Application;
using PeriDock.Core;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Discovery;

public sealed class WindowsDiscovery : IDiscovery
{
    private readonly InventorySources sources;
    private readonly QueryRunner scanRunner;
    private readonly QueryRunner propertyRunner;
    private readonly DeviceWatches watchers;
    private volatile Dictionary<string, string> hidPaths = new();
    private volatile Dictionary<string, string> bluetoothPaths = new();
    private volatile bool disposed;
    public event Action? Changed;
    public event Action<DeviceRemoval>? Removed;

    public WindowsDiscovery() : this(TimeProvider.System) { }
    internal WindowsDiscovery(TimeProvider time) : this(new(), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(3), time) { }

    internal WindowsDiscovery(InventorySources sources, TimeSpan timeout, TimeSpan propertyTimeout, TimeProvider? time = null)
    {
        this.sources = sources;
        scanRunner = new QueryRunner(timeout, time);
        propertyRunner = new QueryRunner(propertyTimeout, time);
        watchers = new(time ?? TimeProvider.System, CreateWatch);
    }

    internal string ResolveBluetooth(string key) => bluetoothPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);
    internal string ResolveHid(string key) => hidPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);

    public bool StartWatching() => !disposed && watchers.Start();
    public bool MaintainWatchers() => !disposed && watchers.Maintain();
    public bool HidWatchReady => !disposed && watchers.HidReady;
    public WatchReadiness WatchState => disposed ? default : watchers.Readiness;
    public void StopWatching() => watchers.Stop();

    private NativeWatch CreateWatch(WatchSource source)
    {
        if (source == WatchSource.Hid)
        {
            NativeDevices.HidD_GetHidGuid(out var hid);
            return new NativeWatch(this, DeviceInformation.CreateWatcher($"System.Devices.InterfaceClassGuid:=\"{{{hid}}}\"",
                [], DeviceInformationKind.DeviceInterface));
        }
        return new NativeWatch(this, DeviceInformation.CreateWatcher(
            BluetoothInventory.Selector(source == WatchSource.LowEnergy),
            BluetoothInventory.Properties, DeviceInformationKind.AssociationEndpoint));
    }

    private sealed class NativeWatch(WindowsDiscovery owner, DeviceWatcher watcher) : IDeviceWatch
    {
        private volatile bool stopped;
        public DeviceWatcherStatus Status => watcher.Status;

        public void Start()
        {
            watcher.Added += Added;
            watcher.Removed += Removed;
            watcher.Updated += Updated;
            watcher.Start();
        }

        private void Added(DeviceWatcher sender, DeviceInformation item)
        {
            if (!stopped) owner.Added(sender, item);
        }

        private void Updated(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            if (!stopped) owner.OnChange(sender, update, false);
        }

        private void Removed(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            if (!stopped) owner.OnChange(sender, update, true);
        }

        public void Dispose()
        {
            stopped = true;
            // A single failed WinRT unsubscribe must not prevent the other detachments.
            TryDetach(() => watcher.Added -= Added);
            TryDetach(() => watcher.Removed -= Removed);
            TryDetach(() => watcher.Updated -= Updated);
            TryDetach(() =>
            {
                if (Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                    watcher.Stop();
            });
        }

        private static void TryDetach(Action detach)
        {
            try { detach(); }
            catch (Exception) { /* The watcher may already have aborted. */ }
        }
    }

    private void Added(DeviceWatcher watcher, DeviceInformation _)
    {
        if (!disposed && Status(watcher) == DeviceWatcherStatus.EnumerationCompleted) Changed?.Invoke();
    }

    private static DeviceWatcherStatus Status(DeviceWatcher watcher)
    {
        try { return watcher.Status; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            return DeviceWatcherStatus.Aborted;
        }
    }

    private void OnChange(DeviceWatcher watcher, DeviceInformationUpdate update, bool gone)
    {
        if (disposed || Status(watcher) is not (DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted))
            return;
        try
        {
            bool? connected = !gone && update.Kind == DeviceInformationKind.AssociationEndpoint
                ? update.Properties.GetValueOrDefault(BluetoothInventory.IsConnected) as bool? : null;
            if (GetRemoval(update.Kind, update.Id, gone, connected) is { } removal)
                Removed?.Invoke(removal);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            // The radio may disappear before the change arrives. A new scan still reconciles every source.
        }
        if (!disposed) Changed?.Invoke();
    }

    internal static DeviceRemoval? GetRemoval(DeviceInformationKind kind, string id, bool gone, bool? connected) =>
        kind switch
        {
            DeviceInformationKind.AssociationEndpoint when gone || connected == false =>
                new DeviceRemoval(DeviceNames.Key("bt:" + id)),
            DeviceInformationKind.DeviceInterface when gone => new DeviceRemoval(DeviceNames.Key(id), IsHidCollection: true),
            _ => null
        };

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
        watchers.Dispose();
        return ValueTask.CompletedTask;
    }
}
