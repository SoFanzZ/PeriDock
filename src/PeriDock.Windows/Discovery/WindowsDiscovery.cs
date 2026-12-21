using PeriDock.Core;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Discovery;

public sealed class WindowsDiscovery : IDiscovery
{
    private readonly List<DeviceWatcher> watchers = [];
    private volatile IReadOnlyDictionary<string, string> hidPaths = new Dictionary<string, string>();
    private volatile IReadOnlyDictionary<string, string> bluetoothPaths = new Dictionary<string, string>();
    private volatile bool disposed;
    public event Action? Changed;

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
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(6));
        var token = deadline.Token;
        var levels = Task.Run(() => BluetoothInventory.TryReadLevels(token), token);
        var usb = CollectAsync((paths, ct) => Task.FromResult(HidInventory.Enumerate(paths, ct)), token);
        var classic = CollectAsync((paths, ct) => BluetoothInventory.EnumerateAsync(false, levels, paths, ct), token);
        var le = CollectAsync((paths, ct) => BluetoothInventory.EnumerateAsync(true, levels, paths, ct), token);
        await Task.WhenAll(usb, classic, le).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var a = await classic.ConfigureAwait(false);
        var b = await le.ConfigureAwait(false);
        var c = await usb.ConfigureAwait(false);
        bluetoothPaths = a.Paths.Concat(b.Paths).ToDictionary();
        hidPaths = c.Paths;
        return new ScanResult([.. a.Items, .. b.Items, .. c.Items], a.Error, c.Error, b.Error);
    }

    private sealed record Section(IReadOnlyList<Endpoint> Items, Dictionary<string, string> Paths, Failure Error);

    // Each source owns its path table. Timed-out native work cannot mutate the published dictionaries.
    private static async Task<Section> CollectAsync(
        Func<Dictionary<string, string>, CancellationToken, Task<IReadOnlyList<Endpoint>>> enumerate, CancellationToken token)
    {
        var paths = new Dictionary<string, string>();
        try
        {
            var work = Task.Run(() => enumerate(paths, token), token);
            _ = work.ContinueWith(t => _ = t.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            var items = await work.WaitAsync(token).ConfigureAwait(false);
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
