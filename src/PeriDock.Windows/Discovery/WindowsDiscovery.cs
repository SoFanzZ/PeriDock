using PeriDock.Application;
using PeriDock.Core;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Discovery;

public sealed class WindowsDiscovery : IDiscovery, IGamepadDiscovery, IBluetoothConnectionEvents, IBluetoothPropertySnapshot
{
    private readonly InventorySources sources;
    private readonly QueryRunner scanRunner;
    private readonly QueryRunner propertyRunner;
    private readonly DeviceWatches watchers;
    private readonly TimeProvider clock;
    private volatile object? gamepadEpoch;
    private IDisposable? gamepadEvents;
    private PollDelay retryGamepadEvents;
    private volatile bool watching;
    private volatile Dictionary<string, string> hidPaths = new();
    private volatile Dictionary<string, string> bluetoothPaths = new();
    private volatile bool disposed;
    public event Action? Changed;
    public event Action<DeviceRemoval>? Removed;
    public event Action<string>? BluetoothConnected;

    public WindowsDiscovery() : this(TimeProvider.System) { }
    internal WindowsDiscovery(TimeProvider time) : this(new(), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(3), time) { }

    internal WindowsDiscovery(InventorySources sources, TimeSpan timeout, TimeSpan propertyTimeout, TimeProvider? time = null,
        Func<WatchSource, IDeviceWatch>? createWatch = null)
    {
        this.sources = sources;
        scanRunner = new QueryRunner(timeout, time);
        propertyRunner = new QueryRunner(propertyTimeout, time);
        clock = time ?? TimeProvider.System;
        watchers = new(clock, createWatch ?? CreateWatch);
    }

    internal string ResolveBluetooth(string key) => bluetoothPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);
    internal string ResolveHid(string key) => hidPaths.TryGetValue(key, out var value)
        ? value : throw new DeviceException(Failure.Disconnected);

    // Watch lifetimes, including the optional source switch, are owned by the dispatcher.
    public bool GamepadsEnabled
    {
        get => gamepadEpoch != null;
        set
        {
            if (disposed || GamepadsEnabled == value) return;
            gamepadEpoch = value ? new object() : null;
            if (!value) StopGamepadEvents();
            else if (watching) MaintainGamepadEvents();
        }
    }

    private bool MaintainGamepadEvents()
    {
        if (gamepadEpoch is not { } epoch || gamepadEvents != null) return true;
        if (!retryGamepadEvents.Due) return false;
        try
        {
            gamepadEvents = sources.Gamepads.Subscribe(
                () => { if (gamepadEpoch == epoch && watching) Changed?.Invoke(); },
                lost => { if (gamepadEpoch == epoch && watching) Removed?.Invoke(lost); });
            return true;
        }
        catch (Exception)
        {
            retryGamepadEvents = new(clock, TimeSpan.FromMinutes(1));
            return false;
        }
    }

    private void StopGamepadEvents()
    {
        var previous = gamepadEvents;
        gamepadEvents = null;
        retryGamepadEvents = default;
        try { previous?.Dispose(); }
        catch (Exception) { /* Failed teardown must not keep the other watchers subscribed. */ }
    }

    internal Observation ReadGamepad(Endpoint device, TimeProvider time, CancellationToken token)
    {
        if (gamepadEpoch is not { } epoch) return Observation.Fault(Failure.Unsupported);
        var result = sources.Gamepads.Read(device, time, token);
        return gamepadEpoch == epoch ? result : Observation.Fault(Failure.Disconnected, LinkState.Offline);
    }

    public bool StartWatching()
    {
        if (disposed) return false;
        watching = true;
        return watchers.Start() & MaintainGamepadEvents();
    }

    public bool MaintainWatchers() => !disposed && watching && (watchers.Maintain() & MaintainGamepadEvents());
    public bool HidWatchReady => !disposed && watchers.HidReady;
    public WatchReadiness WatchState => disposed ? default : watchers.Readiness;
    public void StopWatching()
    {
        watching = false;
        if (GamepadsEnabled) gamepadEpoch = new object();
        StopGamepadEvents();
        watchers.Stop();
    }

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
            watcher.EnumerationCompleted += Enumerated;
            watcher.Start();
        }

        // Initial Added events include already-paired devices. Reconcile once per
        // source after enumeration, including Bluetooth retries that may finish
        // well after the first desktop scan and the HID watcher.
        private void Enumerated(DeviceWatcher sender, object args)
        {
            if (!stopped) owner.OnWatchEvent(this, update: false);
        }

        private void Added(DeviceWatcher sender, DeviceInformation item)
        {
            if (!stopped) owner.OnWatchEvent(this, update: false);
        }

        private void Updated(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            if (!stopped) owner.OnChange(this, update, false);
        }

        private void Removed(DeviceWatcher sender, DeviceInformationUpdate update)
        {
            if (!stopped) owner.OnChange(this, update, true);
        }

        public void Dispose()
        {
            stopped = true;
            // A single failed WinRT unsubscribe must not prevent the other detachments.
            TryDetach(() => watcher.Added -= Added);
            TryDetach(() => watcher.Removed -= Removed);
            TryDetach(() => watcher.Updated -= Updated);
            TryDetach(() => watcher.EnumerationCompleted -= Enumerated);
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

    internal void OnWatchEvent(IDeviceWatch watcher, bool update, DeviceRemoval? removal = null,
        string? connectedKey = null)
    {
        if (disposed || !watching) return;
        var status = Status(watcher);
        if (status != DeviceWatcherStatus.EnumerationCompleted && !(update && status == DeviceWatcherStatus.Started))
            return;
        // Reading WinRT properties can outlive a stop/restart or a single
        // source retry. A retired watcher must not disconnect the new route.
        if (disposed || !watching || !watchers.IsCurrent(watcher)) return;
        if (removal is { } lost)
        {
            try { Removed?.Invoke(lost); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
            {
                // The affected transport may have closed concurrently. Reconcile below.
            }
            if (disposed || !watching || !watchers.IsCurrent(watcher)) return;
        }
        else if (update && connectedKey != null)
        {
            BluetoothConnected?.Invoke(connectedKey);
            if (disposed || !watching || !watchers.IsCurrent(watcher)) return;
        }
        Changed?.Invoke();
    }

    private static DeviceWatcherStatus Status(IDeviceWatch watcher)
    {
        try { return watcher.Status; }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            return DeviceWatcherStatus.Aborted;
        }
    }

    private void OnChange(IDeviceWatch watcher, DeviceInformationUpdate update, bool gone)
    {
        DeviceRemoval? removal = null;
        string? connectedKey = null;
        try
        {
            bool? connected = !gone && update.Kind == DeviceInformationKind.AssociationEndpoint
                ? update.Properties.GetValueOrDefault(BluetoothInventory.IsConnected) as bool? : null;
            removal = GetRemoval(update.Kind, update.Id, gone, connected);
            if (connected == true) connectedKey = DeviceNames.Key("bt:" + update.Id);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            // The radio may disappear before the change arrives. A new scan still reconciles every source.
        }
        OnWatchEvent(watcher, update: true, removal, connectedKey);
    }

    internal static DeviceRemoval? GetRemoval(DeviceInformationKind kind, string id, bool gone, bool? connected) =>
        kind switch
        {
            DeviceInformationKind.AssociationEndpoint when gone || connected == false =>
                new DeviceRemoval(DeviceNames.Key("bt:" + id)),
            DeviceInformationKind.DeviceInterface when gone => new DeviceRemoval(DeviceNames.Key(id), IsHidCollection: true),
            _ => null
        };

    async Task<IReadOnlyList<Endpoint>> IBluetoothPropertySnapshot.ReadBluetoothPropertiesAsync(
        bool classic, bool lowEnergy, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        if (!classic && !lowEnergy) return [];
        var levels = ReadPropertiesAsync(token);
        // Reuse the bounded discovery lanes. This partial snapshot must never
        // publish paths, change presence, or enumerate unrelated USB devices.
        var a = classic ? CollectAsync("classic", (paths, ct) => sources.Bluetooth(false, levels, paths, ct), token) : null;
        var b = lowEnergy ? CollectAsync("ble", (paths, ct) => sources.Bluetooth(true, levels, paths, ct), token) : null;
        var radios = a == null ? null : await a.ConfigureAwait(false);
        var le = b == null ? null : await b.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return [.. radios?.Items ?? [], .. le?.Items ?? []];
    }

    public async Task<ScanResult> ScanAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        var levels = ReadPropertiesAsync(cancellationToken);
        var usb = CollectAsync("hid", sources.Hid, cancellationToken);
        var classic = CollectAsync("classic", (paths, ct) => sources.Bluetooth(false, levels, paths, ct), cancellationToken);
        var le = CollectAsync("ble", (paths, ct) => sources.Bluetooth(true, levels, paths, ct), cancellationToken);
        var epoch = gamepadEpoch;
        var gamepads = epoch == null ? null : CollectAsync("gamepads",
            (_, ct) => Task.FromResult(gamepadEpoch == epoch ? sources.Gamepads.Discover(ct) : []), cancellationToken);
        await Task.WhenAll(usb, classic, le).ConfigureAwait(false);
        var pads = gamepads == null ? null : await gamepads.ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var a = await classic.ConfigureAwait(false);
        var b = await le.ConfigureAwait(false);
        var c = await usb.ConfigureAwait(false);
        bluetoothPaths = a.Paths.Concat(b.Paths).ToDictionary();
        hidPaths = c.Paths;
        if (pads == null || gamepadEpoch != epoch)
            return new ScanResult([.. a.Items, .. b.Items, .. c.Items], a.Error, c.Error, b.Error);
        return new ScanResult([.. a.Items, .. b.Items, .. c.Items, .. pads.Items], a.Error, c.Error, b.Error)
            { GamepadError = pads.Error };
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
        watching = false;
        gamepadEpoch = null;
        StopGamepadEvents();
        watchers.Dispose();
        return ValueTask.CompletedTask;
    }
}
