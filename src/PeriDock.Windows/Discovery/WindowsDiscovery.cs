using PeriDock.Core;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Discovery;

public sealed class WindowsDiscovery : IDiscovery
{
    private readonly List<DeviceWatcher> watchers = [];
    private volatile IReadOnlyDictionary<string, string> hidPaths = new Dictionary<string, string>();
    private volatile IReadOnlyDictionary<string, string> bluetoothPaths = new Dictionary<string, string>();
    private bool disposed;
    public event Action? Changed;

    internal string ResolveBluetooth(string key) => bluetoothPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);
    internal string ResolveHid(string key) => hidPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);

    public bool StartWatching()
    {
        if (disposed || watchers.Count > 0) return false;
        try
        {
            foreach (bool le in new[] { false, true })
                Watch(DeviceInformation.CreateWatcher(BluetoothInventory.Selector(le),
                    BluetoothInventory.Properties, DeviceInformationKind.AssociationEndpoint));
            NativeDevices.HidD_GetHidGuid(out var hid);
            Watch(DeviceInformation.CreateWatcher($"System.Devices.InterfaceClassGuid:=\"{{{hid}}}\"",
                [], DeviceInformationKind.DeviceInterface));
            return true;
        }
        catch (Exception) { StopWatching(); return false; }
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
        var usb = CollectAsync(false, cancellationToken);
        var bluetooth = CollectAsync(true, cancellationToken);
        await Task.WhenAll(usb, bluetooth).ConfigureAwait(false);
        var a = await bluetooth.ConfigureAwait(false);
        var b = await usb.ConfigureAwait(false);
        return new ScanResult([.. a.Items, .. b.Items], a.Error, b.Error);
    }

    private async Task<(IReadOnlyList<Endpoint> Items, Failure Error)> CollectAsync(bool bluetooth, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(6));
        var paths = new Dictionary<string, string>();
        var ct = deadline.Token;
        try
        {
            var work = bluetooth
                ? Task.Run(() => BluetoothInventory.EnumerateAsync(paths, ct), ct)
                : Task.Run(() => HidInventory.Enumerate(paths, ct), ct);
            var items = await work.WaitAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (bluetooth) bluetoothPaths = paths;
            else hidPaths = paths;
            return (items, Failure.None);
        }
        catch (Exception ex) when (!token.IsCancellationRequested) { return ([], DeviceErrors.From(ex)); }
    }

    public ValueTask DisposeAsync()
    {
        disposed = true;
        StopWatching();
        return ValueTask.CompletedTask;
    }
}
