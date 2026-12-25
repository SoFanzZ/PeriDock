using PeriDock.Core;

namespace PeriDock.Application;

public readonly record struct DeviceSnapshot(DateTimeOffset CapturedAt, IReadOnlyList<DeviceCard> Cards,
    ListOrder Order, int HistoryDays);

public sealed partial class DeviceMonitor : IAsyncDisposable
{
    private sealed class Session
    {
        public CancellationTokenSource Stop { get; } = new();
        public bool Running;
        public bool ReadingDetails;
        public bool CheckedHeadsetService;
        public IDeviceAdapter? Adapter;
        public Capability Capabilities;
        public DeviceFeatures? Extra;
        public Registration? Registration;
        public IAsyncDisposable? Subscription;
        public int RetryCount;
        public HashSet<string>? NotifiedDuringRead;
        public PollDelay SnapshotDeadline;
    }

    private sealed class Route(Endpoint device, Telemetry telemetry)
    {
        public Endpoint Device = device;
        public Telemetry Samples = telemetry;
        public string DiscoveryId = device.Id;
        public Session Session = new();
        public bool Present = true;
        public long LastSeen;
        public PollDelay LinkCooldown;
        public bool PreviewEnabled;
        public int Failures;
        public PollDelay Poll;
        public long UpdateNumber;
    }

    private readonly object sync = new();
    private readonly Dictionary<string, Route> routes = [];
    private readonly HashSet<Task> pending = [];
    private readonly HashSet<string> releasedBuses = [];
    private readonly SemaphoreSlim scanning = new(1, 1);
    private CancellationTokenSource discoveryEpoch = new();
    private bool queuedAutomaticScan;
    private HashSet<DeviceRemoval>? removedWhileScanning;
    private readonly IDiscovery discovery;
    private readonly IReadOnlyList<IDeviceAdapter> adapters;
    private readonly TimeProvider time;
    private readonly QueryRunner runner;
    private Preferences preferences;
    private bool suspended, disposed;
    private int generation;

    public event Action? Changed;
    public event Action<Preferences>? SaveRequested;
    public event Action<Failure>? Fault;
    public Failure BluetoothError { get; private set; }
    public Failure UsbError { get; private set; }

    public DeviceMonitor(IDiscovery discovery, IEnumerable<IDeviceAdapter> adapters, Preferences preferences,
        TimeProvider time, TimeSpan? timeout = null)
    {
        this.discovery = discovery;
        this.adapters = adapters.ToArray();
        this.preferences = preferences.Copy();
        this.time = time;
        runner = new QueryRunner(timeout ?? TimeSpan.FromSeconds(6), time);
        discovery.Removed += OnRemoved;
    }

    public Preferences Settings { get { lock (sync) return preferences.Copy(); } }

    public IReadOnlyList<DeviceCard> Snapshot() => Capture().Cards;

    public DeviceSnapshot Capture()
    {
        lock (sync)
        {
            var now = time.GetUtcNow();
            var cards = DeviceLayout.Cards(routes.Values.Select(r =>
            {
                var view = r.Samples.View(r.Device, Paused(r), now);
                var extra = !view.Paused && view.State == LinkState.Online ? r.Session.Extra : null;
                var features = extra is null ? view.Features : view.Features is null ? extra :
                    view.Features with { Firmware = extra.Firmware ?? view.Features.Firmware };
                return view with
                {
                    BusReleased = releasedBuses.Contains(r.Device.BusId),
                    PreviewEnabled = r.PreviewEnabled, Capabilities = r.Session.Capabilities, Features = features
                };
            }), preferences);
            return new(now, cards, preferences.Sort, preferences.HistoryDays);
        }
    }

    private string Group(Route route) => DeviceLayout.GroupOf(route.Device, preferences);
    private bool Paused(Route route) => preferences.For(Group(route)).Paused || releasedBuses.Contains(route.Device.BusId);
    private void Save() => SaveRequested?.Invoke(preferences.Copy());

    // A healthy watcher triggers discovery on changes. Between events only scan when a read
    // is due, with a separate slow fallback in the desktop host for lost watcher events.
    public bool HasDueReads()
    {
        lock (sync)
            return !disposed && !suspended && routes.Values.Any(route => route.Present &&
                !route.Session.Running && (!route.Device.IsBluetooth || route.Device.Connection == LinkState.Online) &&
                !Paused(route) && NeedsRead(route));
    }

    private static bool NeedsRead(Route route) => route.Poll.Due ||
        (route.Session.Subscription != null && route.Samples.MultipleParts &&
            route.Session.SnapshotDeadline.Scheduled && route.Session.SnapshotDeadline.Due);

    // Scans serialize independently of channel queries. A slow mouse cannot delay publishing a Bluetooth result.
    public async Task RefreshAsync(bool force = false, string? only = null)
    {
        int epoch;
        CancellationToken token;
        lock (sync)
        {
            if (disposed || suspended || (!force && queuedAutomaticScan)) return;
            // Keep one trailing discovery after an event burst. Explicit user requests keep their target.
            if (!force) queuedAutomaticScan = true;
            epoch = generation;
            token = discoveryEpoch.Token;
        }
        try { await scanning.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }
        finally
        {
            if (!force) lock (sync) queuedAutomaticScan = false;
        }
        List<Task> jobs = [];
        try
        {
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return;
                removedWhileScanning = [];
            }
            var scan = await discovery.ScanAsync(token).ConfigureAwait(false);
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return;
                BluetoothError = scan.CombinedBluetoothError;
                UsbError = scan.UsbError;
                Reconcile(scan);
                foreach (var route in routes.Values)
                {
                    if (!route.Present || Paused(route) || route.Session.Running) continue;
                    bool requested = force && (only == null || Group(route) == only);
                    if (!requested && !NeedsRead(route)) continue;
                    if (route.Device.IsBluetooth && route.Device.Connection != LinkState.Online) continue;
                    if (route.Device.PreviewProtocol && !route.PreviewEnabled)
                    {
                        route.Samples.Invalidate(LinkState.Unknown, Failure.PreviewDisabled);
                        route.Poll = PollDelay.Disabled;
                        continue;
                    }
                    IDeviceAdapter? adapter;
                    try
                    {
                        adapter = adapters.FirstOrDefault(x => x.Matches(route.Device));
                        route.Session.Adapter = adapter;
                        route.Session.Capabilities = adapter?.Capabilities(route.Device) ?? Capability.None;
                    }
                    catch (Exception ex)
                    {
                        var error = DeviceErrors.From(ex);
                        route.Samples.Invalidate(LinkState.Unknown, error);
                        SetDue(route, error);
                        Fault?.Invoke(error);
                        continue;
                    }
                    if (adapter is null)
                    {
                        route.Samples.Invalidate(LinkState.Unknown, Failure.Unsupported);
                        route.Poll = PollDelay.Disabled;
                        continue;
                    }
                    if (route.Session.Subscription == null && route.Session.Registration is { RetryOnRequest: true } registration &&
                        (requested || (registration.RetryAfter.Scheduled && registration.RetryAfter.Due)))
                        route.Session.Registration = null;
                    route.Session.NotifiedDuringRead = null;
                    route.Session.Running = true;
                    route.LinkCooldown = new(time, TimeSpan.FromMinutes(1));
                    // A Windows aggregate can hide independent BAS readings. Check once per
                    // headset session, then follow the normal schedule for the winning source.
                    bool probe = !route.Session.CheckedHeadsetService && route.Device is
                        { Kind: DeviceKind.Headset, Link: LinkKind.BluetoothLE };
                    route.Session.CheckedHeadsetService |= probe;
                    bool fresh = requested || probe || MatchesOfflineCache(route.Device) || route.Samples.View(route.Device, false, time.GetUtcNow()).Stale ||
                        route.Samples.Last.Any(c => c.Value.Source == Origin.Gatt);
                    var job = ReadAsync(route, route.Session, route.Device, adapter, route.UpdateNumber, fresh);
                    Track(job);
                    jobs.Add(job);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            var failure = DeviceErrors.From(ex);
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return;
                BluetoothError = UsbError = failure;
                foreach (var route in routes.Values) Invalidate(route, LinkState.Unknown, failure);
            }
            Fault?.Invoke(failure);
        }
        finally
        {
            lock (sync) removedWhileScanning = null;
            scanning.Release();
        }
        Changed?.Invoke();
        await Task.WhenAll(jobs).ConfigureAwait(false);
    }

    // Never debounce a disconnection. Even if the same path returns immediately it is a new session.
    private void OnRemoved(DeviceRemoval removal)
    {
        bool changed = false;
        lock (sync)
        {
            if (disposed || suspended) return;
            removedWhileScanning?.Add(removal);
            foreach (var route in routes.Values)
            {
                if (!route.Present || !removal.Affects(route.Device)) continue;
                route.Present = false;
                route.PreviewEnabled = false;
                Invalidate(route, LinkState.Offline, Failure.Disconnected);
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
    }

    // A connected Windows endpoint can expose its offline level for a while before the property changes.
    private int? OfflineLevel(Endpoint device) => device.IsBluetooth &&
        preferences.OfflineLevels.TryGetValue(device.Id, out int cached) ? cached : null;

    private bool MatchesOfflineCache(Endpoint device) =>
        device.SystemPercent.HasValue && OfflineLevel(device) == device.SystemPercent;

    private void RememberOffline(Route route)
    {
        if (!route.Device.IsBluetooth || route.Device.SystemPercent is not (>= 0 and <= 100)) return;
        int level = route.Device.SystemPercent.Value;
        route.Samples.RememberCache(level, time.GetUtcNow());
        if (MatchesOfflineCache(route.Device)) return;
        preferences.OfflineLevels[route.Device.Id] = level;
        Save();
    }

    private void Reconcile(ScanResult scan)
    {
        var seen = new HashSet<string>();
        foreach (var original in scan.Endpoints)
        {
            if (removedWhileScanning is { Count: > 0 } lost && lost.Any(item => item.Affects(original))) continue;
            if (!seen.Add(original.Id)) continue;
            var device = original.Key is { Slot: not null, Child: null } &&
                preferences.Bindings.TryGetValue(original.Id, out var token)
                ? original with { Key = original.Key with { Child = token } } : original;
            if (!routes.TryGetValue(original.Id, out var route))
            {
                var telemetry = new Telemetry(preferences.Last.GetValueOrDefault(device.Id), time);
                route = new Route(device, telemetry) { DiscoveryId = original.Id };
                routes.Add(original.Id, route);
            }
            else
            {
                var previous = route.Device;
                bool replaced = !route.Present || previous.Name != device.Name ||
                    previous.PreviewProtocol != device.PreviewProtocol ||
                    previous.ConfirmedIdentity != device.ConfirmedIdentity ||
                    !(previous.Interfaces ?? []).SequenceEqual(device.Interfaces ?? []);
                if (replaced) route.PreviewEnabled = false;
                if (replaced || previous.Connection != device.Connection)
                    Invalidate(route, device.Connection, Failure.Unavailable, rememberPrevious: device.SystemPercent == null);
                if (previous.SystemPercent != device.SystemPercent || previous.DiscoveryError != device.DiscoveryError)
                {
                    // A completed property read may still refer to an older discovery snapshot.
                    if (route.Session.Running) Invalidate(route, device.Connection, Failure.Unavailable);
                    route.Poll = default;
                }
                route.Device = device;
                route.Present = true;
            }

            route.LastSeen = time.GetTimestamp();
            if (device.IsBluetooth && device.Connection != LinkState.Online)
            {
                RememberOffline(route);
                route.Samples.Invalidate(device.Connection,
                    device.Connection == LinkState.Offline ? Failure.Disconnected : Failure.Unavailable);
            }
        }
        foreach (var pair in routes)
        {
            if (seen.Contains(pair.Key) || !pair.Value.Present) continue;
            var error = scan.ErrorFor(pair.Value.Device.Link);
            pair.Value.Present = false;
            pair.Value.PreviewEnabled = false;
            Invalidate(pair.Value, error == Failure.None ? LinkState.Offline : LinkState.Unknown,
                error == Failure.None ? Failure.Disconnected : error);
        }

        // Keep recent offline cards for comparison and manual merging. Hot-plugging transient USB devices must
        // not leave an unbounded set of inactive sessions in a long-lived tray process.
        if (routes.Count > 64)
        {
            var expired = routes.Values.Where(r => !r.Present && !preferences.Devices.ContainsKey(Group(r))
                    && !preferences.Groups.ContainsKey(r.Device.Id) && preferences.Pinned != Group(r))
                .OrderByDescending(r => r.LastSeen).Skip(64).ToArray();
            foreach (var route in expired)
            {
                routes.Remove(route.DiscoveryId);
                Track(EndSessionAsync(route.Session, route.Device.BusId));
            }
        }
    }

    private async Task ReadAsync(Route route, Session active, Endpoint endpoint, IDeviceAdapter adapter, long start, bool fresh)
    {
        var token = active.Stop.Token;
        try
        {
            var report = await runner.RunAsync(endpoint.BusId, ct =>
            {
                CheckAdmission(route, active, token);
                return fresh ? adapter.ReadFreshAsync(endpoint, ct) : adapter.ReadAsync(endpoint, ct);
            }, token).ConfigureAwait(false);
            lock (sync)
            {
                if (!IsActive(route, active)) return;
                if (start == route.UpdateNumber) Accept(route, report);
                else if (active.NotifiedDuringRead is { Count: > 0 } newer && report.IsSnapshot &&
                    report.Error == Failure.None && report.State == LinkState.Online && report.HasValidCells(time.GetUtcNow()))
                {
                    // A newer push wins for its own part. Keep independent siblings from the
                    // concurrent read, without retiring a pushed part missing from that read.
                    var other = report.Cells.Where(c => !newer.Contains(c.Part)).ToArray();
                    if (other.Length != 0) Accept(route, report with { Cells = other, IsSnapshot = false });
                }
                if (active.Subscription != null) active.SnapshotDeadline = route.Poll;
            }
            Changed?.Invoke();
            if (report.State == LinkState.Online && report.Error is Failure.None or Failure.Unsupported &&
                active.Capabilities.HasFlag(Capability.Notifications))
                await SubscribeAsync(route, active, endpoint, adapter, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var reason = DeviceErrors.From(ex);
            lock (sync)
            {
                if (!IsActive(route, active)) return;
                // A missing optional notification service must not invalidate a valid system property.
                if (route.UpdateNumber == start) Accept(route, Observation.Fault(reason,
                    reason == Failure.Timeout ? LinkState.NoResponse : LinkState.Unknown));
                if (active.Subscription != null) active.SnapshotDeadline = route.Poll;
            }
            Fault?.Invoke(reason);
            Changed?.Invoke();
        }
        finally
        {
            lock (sync)
            {
                active.NotifiedDuringRead = null;
                active.Running = false;
            }
        }
    }

    // Recheck after waiting for the receiver lock. A handoff invalidates several routes under one state lock.
    private void CheckAdmission(Route route, Session active, CancellationToken token)
    {
        lock (sync)
            if (!IsActive(route, active)) throw new OperationCanceledException(token);
    }

    private bool IsActive(Route route, Session active) =>
        !disposed && !suspended && route.Session == active && route.Present && !Paused(route);

    private void Accept(Route route, Observation report)
    {
        route.UpdateNumber++;
        var now = time.GetUtcNow();
        bool rebound = false;
        if (route.Device.Key.Slot.HasValue && report.State == LinkState.Online && report.Error == Failure.None &&
            report.BindingToken is { } child && route.Device.Key.Child != child)
        {
            if (child.Length != 32 || !child.All(char.IsAsciiHexDigit) || !report.HasValidCells(now))
                report = Observation.Fault(Failure.InvalidReport);
            else
            {
                preferences.Bindings[route.DiscoveryId] = child;
                route.Device = route.Device with { Key = route.Device.Key with { Child = child } };
                route.Samples = new Telemetry(preferences.Last.GetValueOrDefault(route.Device.Id), time);
                route.Session.Extra = null;
                rebound = true;
            }
        }
        bool stored = route.Samples.Apply(report, now, route.Device.SystemPercent, OfflineLevel(route.Device));
        if (stored && route.Device.IsBluetooth) preferences.OfflineLevels.Remove(route.Device.Id);
        var error = route.Samples.View(route.Device, false, now).Error;
        route.Failures = error is Failure.None or Failure.Cached ? 0 : Math.Min(route.Failures + 1, 10);
        SetDue(route, error);
        if (stored || rebound)
        {
            preferences.Last[route.Device.Id] = route.Samples.Last;
            Save();
        }
    }

    private void SetDue(Route route, Failure error)
    {
        if (error == Failure.None && route.Samples.HasPendingZero) error = Failure.Pending;
        var span = PollPolicy.Next(route.Device, error, route.Failures, route.Session.Subscription is not null);
        route.Poll = new(time, span);
    }

    private Task Invalidate(Route route, LinkState state, Failure reason, bool rememberPrevious = true)
    {
        if (state == LinkState.Offline && rememberPrevious) RememberOffline(route);
        var previous = route.Session;
        route.Session = new Session();
        route.Failures = 0;
        route.Poll = default;
        route.Samples.Invalidate(state, reason);
        var task = EndSessionAsync(previous, route.Device.BusId);
        Track(task);
        return task;
    }

    private async Task EndSessionAsync(Session previous, string bus)
    {
        try
        {
            var cancel = previous.Stop.CancelAsync();
            // Enqueue teardown before another session can subscribe. A late CCCD disable would silence it.
            if (previous.Subscription is { } lease)
                await Task.WhenAll(cancel, CloseSubscriptionAsync(bus, lease)).ConfigureAwait(false);
            else await cancel.ConfigureAwait(false);
        }
        finally { previous.Stop.Dispose(); }
    }

    private Task CloseSubscriptionAsync(string bus, IAsyncDisposable lease) =>
        runner.SerializeAsync(bus, () => ReleaseAsync(lease), CancellationToken.None);

    private static async Task ReleaseAsync(IAsyncDisposable resource)
    {
        try { await resource.DisposeAsync().ConfigureAwait(false); }
        catch (Exception) { /* Device removal can invalidate an outstanding native subscription. */ }
    }

    private void Track(Task work)
    {
        if (work.IsCompletedSuccessfully) return;
        pending.Add(work);
        _ = work.ContinueWith(t =>
        {
            lock (sync) pending.Remove(t);
            if (t.Exception is not null) Fault?.Invoke(Failure.SystemError);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
