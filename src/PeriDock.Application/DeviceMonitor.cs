using PeriDock.Core;

namespace PeriDock.Application;

public readonly record struct DeviceSnapshot(DateTimeOffset CapturedAt, IReadOnlyList<DeviceCard> Cards,
    ListOrder Order, int HistoryDays)
{
    // Null means the lookup is inactive or invalid. An empty set means it is still waiting.
    public IReadOnlySet<string>? UsbMatches { get; init; }
    public bool AutomaticReading { get; init; } = true;
}

// Only explicit refreshes collect skipped channel IDs. Never infer a cooldown
// from wall time, the age of a previous reading or a successful inventory scan.
public readonly record struct RefreshResult(bool Completed, IReadOnlySet<string>? CoolingDown = null,
    IReadOnlySet<string>? InProgress = null)
{
    // Report the remaining protective delay at display time, after any slower
    // devices have finished. This does not advance the next automatic read.
    public IReadOnlyDictionary<string, PollDelay>? Protection { get; init; }
    public int? SecondsLeft(string channel)
    {
        if (Protection?.TryGetValue(channel, out var delay) != true) return null;
        double seconds = delay.Remaining.TotalSeconds;
        return seconds is > 0 and <= 3600 ? (int)Math.Ceiling(seconds) : null;
    }
}

public sealed partial class DeviceMonitor : IAsyncDisposable
{
    private sealed class Session
    {
        private static long nextPreviewId;
        public long TransportId { get; } = Interlocked.Increment(ref nextPreviewId);
        public long PreviewId { get; private set; } = Interlocked.Increment(ref nextPreviewId);
        public void ExpirePreview() => PreviewId = Interlocked.Increment(ref nextPreviewId);
        public CancellationTokenSource Stop { get; } = new();
        public bool Running;
        public bool ReadingDetails;
        public bool CheckedHeadsetService;
        public bool BluetoothWakeRequested;
        public bool BluetoothReturning;
        public PollDelay BluetoothReview;
        public Failure DirectReadError;
        public bool ResolvedPlaceholder;
        public IDeviceAdapter? Adapter;
        public DeviceKind? ReportedKind;
        public string? SlotModel;
        public Capability Capabilities;
        public DeviceFeatures? Extra;
        public Registration? Registration;
        public IAsyncDisposable? Subscription;
        public int RetryCount;
        public Queue<Observation>? PendingNotifications;
        public bool AwaitingBatteryRead;
        public DateTimeOffset ReadStarted;
        public PollDelay SnapshotDeadline;
        public LinkWatch? Watch;
        public bool ActivityUsed;
        public ReceiverWakeTarget? WakeTarget;
        public PollDelay WakeDelay;
        public SlotFeed? SlotFeed;
        public bool TriedSlotFeed;
        public bool SlotWakePending;
        public bool SlotOffline;
        public PollDelay SlotWakeCooldown;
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
        public PollDelay ReadCooldown;
        public bool PreviewEnabled;
        public string? ReadingFingerprint;
        public ReadingMode Mode;
        public int ReadingErrors;
        public PreviewStop InterruptedBy;
        public void StopTrial(PreviewStop reason)
        {
            if (PreviewEnabled) InterruptedBy = reason;
            PreviewEnabled = false;
        }
        public int Failures;
        public PollDelay Poll;
        public long UpdateNumber;
        public int? SessionOfflineLevel;
        public bool BluetoothWakeUsed;
        public PollDelay BluetoothReviewCooldown;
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
    private readonly Func<bool>? automaticReadReady;
    private Preferences preferences;
    private bool suspended, disposed;
    private int generation;

    public event Action? Changed;
    public event Action<Preferences>? SaveRequested;
    public event Action<Failure>? Fault;
    public Failure BluetoothError { get; private set; }
    public Failure UsbError { get; private set; }
    public Failure GamepadError { get; private set; }

    public DeviceMonitor(IDiscovery discovery, IEnumerable<IDeviceAdapter> adapters, Preferences preferences,
        TimeProvider time, TimeSpan? timeout = null, Func<bool>? automaticReadReady = null)
    {
        this.discovery = discovery;
        this.adapters = adapters.ToArray();
        this.preferences = preferences.Copy();
        ClearHiddenPin();
        this.time = time;
        this.automaticReadReady = automaticReadReady;
        runner = new QueryRunner(timeout ?? TimeSpan.FromSeconds(6), time);
        if (discovery is IGamepadDiscovery optional) optional.GamepadsEnabled = preferences.GamepadsEnabled;
        discovery.Removed += OnRemoved;
        if (discovery is IBluetoothConnectionEvents radio) radio.BluetoothConnected += OnBluetoothConnected;
    }

    public Preferences Settings { get { lock (sync) return preferences.Copy(); } }

    public IReadOnlyList<DeviceCard> Snapshot() => Capture().Cards;

    public DeviceSnapshot Capture()
    {
        lock (sync)
        {
            var now = time.GetUtcNow();
            var cards = DeviceLayout.Cards(routes.Values.Where(DisplayRoute).Select(r =>
            {
                var group = Group(r);
                var options = preferences.For(group);
                var released = releasedBuses.Contains(r.Device.BusId);
                var view = r.Samples.View(r.Device, options.Paused || released, now);
                var extra = !view.Paused && view.State == LinkState.Online ? r.Session.Extra : null;
                var features = extra is null ? view.Features : view.Features is null ? extra :
                    view.Features with { Firmware = extra.Firmware ?? view.Features.Firmware };
                var (slots, session) = PreviewState(r);
                return view with
                {
                    Device = DisplayEndpoint(r), EnabledSlots = slots, PreviewSession = session,
                    TransportSession = r.Session.TransportId,
                    Discovered = r.Present,
                    ReceiverReportsOffline = r.Present && (r.Session.Watch?.Link.Online == false || r.Session.SlotOffline) &&
                        view is { State: LinkState.Offline, Error: Failure.Disconnected },
                    DirectReadError = r.Present && view.CanUseReadings && view.Current is [{ Value.Source: Origin.Windows }]
                        ? r.Session.DirectReadError : Failure.None,
                    ResolvedPlaceholder = r.Session.ResolvedPlaceholder,
                    BusReleased = released,
                    ReadingMode = r.Mode, CanRememberReading = CanRemember(r),
                    AutomaticCandidate = r.ReadingFingerprint != null && r.Device.AutoReadCandidate,
                    InterruptedBy = r.Device.PreviewProtocol ? r.InterruptedBy : PreviewStop.None,
                    ChargeStartedAtTarget = chargeReminders.StartedAtTarget(group, view, options.ChargeTarget),
                    PreviewEnabled = r.PreviewEnabled, Capabilities = r.Session.Capabilities, Features = features
                };
            }), preferences);
            return new(now, cards, preferences.Sort, preferences.HistoryDays)
            {
                UsbMatches = FindUsbCards(), AutomaticReading = preferences.AutomaticReading
            };
        }
    }

    private string Group(Route route) => DeviceLayout.GroupOf(route.Device, preferences);
    private bool Paused(Route route) => preferences.For(Group(route)).Paused || releasedBuses.Contains(route.Device.BusId);
    private void ClearHiddenPin()
    {
        if (preferences.Pinned is { } id && preferences.For(id).Hidden)
            preferences = preferences with { Pinned = null };
    }

    private void Save()
    {
        ClearHiddenPin();
        SaveRequested?.Invoke(preferences.Copy());
    }

    // A healthy watcher triggers discovery on changes. Between events only scan when a read
    // is due, with a separate slow fallback in the desktop host for lost watcher events.
    public bool HasDueReads()
    {
        lock (sync)
            return !disposed && !suspended && routes.Values.Any(route => route.Present &&
                !route.Session.Running && (!route.Device.IsBluetooth || route.Device.Connection == LinkState.Online) &&
                !Paused(route) && (NeedsRead(route) || route.Device.PreviewProtocol && !readingInventoryReady &&
                    UsbError == Failure.None && automaticReadReady?.Invoke() == true));
    }

    private static bool NeedsRead(Route route) => route.ReadCooldown.Due && (route.Poll.Due ||
        route.Session.BluetoothWakeRequested || route.Samples.NeedsPostChargeRead ||
        (route.Session.Subscription != null && route.Session.SnapshotDeadline.Scheduled &&
            (route.Samples.MultipleParts || route.Session.Subscription is IBatteryLevelSubscription { MultipleBatteries: true }) &&
            route.Session.SnapshotDeadline.Due));

    // Scans serialize independently of channel queries. A slow mouse cannot delay publishing a Bluetooth result.
    public async Task<RefreshResult> RefreshAsync(bool force = false, string? only = null, string? channel = null)
    {
        int epoch;
        CancellationToken token;
        lock (sync)
        {
            if (disposed || suspended || (!force && queuedAutomaticScan)) return default;
            // Keep one trailing discovery after an event burst. Explicit user requests keep their target.
            if (!force) queuedAutomaticScan = true;
            epoch = generation;
            token = discoveryEpoch.Token;
        }
        try { await scanning.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException) { return default; }
        finally
        {
            if (!force) lock (sync) queuedAutomaticScan = false;
        }
        List<Task> jobs = [];
        int? initialWatch;
        HashSet<string>? cooling = null, running = null;
        Dictionary<string, PollDelay>? protection = null;
        try
        {
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return default;
                removedWhileScanning = [];
                inventoryReady = false;
                initialWatch = automaticReadReady?.Invoke() == true ? watchGeneration : null;
            }
            var scan = await discovery.ScanAsync(token).ConfigureAwait(false);
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return default;
                BluetoothError = scan.CombinedBluetoothError;
                UsbError = scan.UsbError;
                GamepadError = preferences.GamepadsEnabled ? scan.GamepadError : Failure.None;
                // A watcher becoming ready midway cannot vouch for the first half of a scan.
                readingInventoryReady = initialWatch == watchGeneration && automaticReadReady?.Invoke() == true;
                Reconcile(scan);
                if (UsbError == Failure.None) RecordUsbRemovals();
                else originalUsb = null;
                inventoryReady = true;
                Dictionary<string, Task>? slotBatches = null;
                foreach (var route in routes.Values)
                {
                    if (!route.Present || Paused(route) || route.Session.Subscription is IStatusSubscription)
                        continue;
                    bool requested = force && (only == null || Group(route) == only) &&
                        (channel == null || route.Device.Id == channel);
                    if (route.Session.Running)
                    {
                        if (requested) (running ??= []).Add(route.Device.Id);
                        continue;
                    }
                    if (route.Device.IsBluetooth && route.Device.Connection != LinkState.Online) continue;
                    if (route.Device.PreviewProtocol && !route.PreviewEnabled)
                    {
                        if (requested || route.Poll.Due)
                        {
                            route.Samples.Invalidate(LinkState.Unknown, Failure.PreviewDisabled);
                            route.Poll = PollDelay.Disabled;
                        }
                        continue;
                    }
                    // An early manual retry cannot confirm this level. Counting it as
                    // another unstable sample would postpone the scheduled follow-up.
                    if (requested && (!route.ReadCooldown.Due || route.Samples.NeedsWakeConfirmation && !route.Poll.Due))
                    {
                        (cooling ??= []).Add(route.Device.Id);
                        (protection ??= [])[route.Device.Id] = route.Samples.NeedsWakeConfirmation &&
                            route.Poll.Remaining > route.ReadCooldown.Remaining ? route.Poll : route.ReadCooldown;
                        continue;
                    }
                    // A bound cable can arrive in the same scan as the hint.
                    // Keep the original poll deadline if the hint no longer applies.
                    if (route.Session.BluetoothWakeRequested && (route.Poll.Due || OtherModeActive(route)))
                        route.Session.BluetoothWakeRequested = false;
                    if (!requested && !NeedsRead(route)) continue;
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
                        CheckReadingFailure(route, error);
                        Fault?.Invoke(error);
                        continue;
                    }
                    if (adapter is null || (route.Device.ListenOnly && !route.Session.Capabilities.HasFlag(Capability.Notifications)))
                    {
                        // A directly attached keyboard can be online without any battery service.
                        // Never infer a live wireless child from the presence of its receiver.
                        var state = route.Device.ConfirmsPresence
                            ? LinkState.Online : LinkState.Unknown;
                        route.Samples.Invalidate(state, Failure.Unsupported);
                        route.Poll = PollDelay.Disabled;
                        CheckReadingFailure(route, Failure.Unsupported);
                        continue;
                    }
                    if (route.Session.Subscription == null && route.Session.Registration is { RetryOnRequest: true } registration &&
                        (requested || (registration.RetryAfter.Scheduled && registration.RetryAfter.Due)))
                        route.Session.Registration = null;
                    // A Windows aggregate can hide independent BAS readings. Check once per
                    // headset session, then follow the normal schedule for the winning source.
                    bool probe = !route.Session.CheckedHeadsetService && route.Device is
                        { Kind: DeviceKind.Headset, Link: LinkKind.BluetoothLE };
                    route.Session.CheckedHeadsetService |= probe;
                    bool fresh = requested || probe || route.Session.BluetoothWakeRequested ||
                        route.Samples.HasAbsentParts || MatchesOfflineCache(route) ||
                        route.Samples.NeedsDirectRead(route.Device, time.GetUtcNow());
                    // Give each explicitly selected slot its own bounded query interval.
                    // A batch of sleeping siblings must not spend a later slot's timeout
                    // before it has even reached the receiver. Other buses stay concurrent.
                    bool slotted = IsSlotted(route.Device);
                    var prior = slotted ? slotBatches?.GetValueOrDefault(route.Device.BusId) : null;
                    var job = StartRead(route, adapter, fresh, prior);
                    if (slotted) (slotBatches ??= [])[route.Device.BusId] = job;
                    jobs.Add(job);
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return default; }
        catch (Exception ex)
        {
            var failure = DeviceErrors.From(ex);
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return default;
                BluetoothError = UsbError = failure;
                originalUsb = null;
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
        return new(!token.IsCancellationRequested, cooling, running) { Protection = protection };
    }

    // A GATT disconnect can precede an AEP update without Windows ever enumerating
    // the intervening offline state. Bring one read forward on the existing scan.
    // The hint cannot make a device online or clear its stale property guard.
    private void OnBluetoothConnected(string key)
    {
        lock (sync)
        {
            if (disposed || suspended) return;
            foreach (var route in routes.Values)
            {
                if (!route.Present || !route.Device.IsBluetooth || route.Device.BusId != key ||
                    route.Device.Connection != LinkState.Online || route.Samples.Error != Failure.Disconnected ||
                    route.BluetoothWakeUsed || route.Session.Running || route.Poll.Due ||
                    !route.ReadCooldown.Due || route.Device.PollSensitive || Paused(route) || OtherModeActive(route))
                    continue;
                route.Session.BluetoothWakeRequested = true;
            }
        }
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
                MarkAbsent(route, Failure.None);
                changed = true;
            }
            if (changed) RecordUsbRemovals();
        }
        if (changed) Changed?.Invoke();
    }

    private void MarkAbsent(Route route, Failure error)
    {
        RetireBrokenPipeDelay(route, error);
        route.Present = false;
        route.StopTrial(PreviewStop.Connection);
        Invalidate(route, error == Failure.None ? LinkState.Offline : LinkState.Unknown,
            error == Failure.None ? Failure.Disconnected : error);
        if (route.Device.IsWired && error == Failure.None)
            RecheckBoundWireless(Group(route), unplugged: true);
    }

    private void RecheckBoundWireless(string group, bool unplugged)
    {
        foreach (var peer in routes.Values)
        {
            if (!peer.Present || Paused(peer) || Group(peer) != group) continue;
            var device = peer.Device;
            bool radio = device.Link is LinkKind.Receiver or LinkKind.NearLink;
            if (!radio && device.Link != LinkKind.GamepadWireless && !(device.IsBluetooth && device.Connection == LinkState.Online)) continue;
            // Plugging in must not wake sleeping devices. After unplugging, allow one
            // immediate link check for a dongle even during its normal sleep backoff.
            if (!peer.Samples.HasLiveEvidence && !peer.Session.Running && !(radio && unplugged)) continue;
            if (device.IsBluetooth) RememberOffline(peer);
            Invalidate(peer, LinkState.Unknown, Failure.Unavailable);
        }
    }

    // A connected Windows endpoint can expose its offline level for a while before the property changes.
    private int? OfflineLevel(Route route) => route.SessionOfflineLevel ??
        (preferences.OfflineLevels.TryGetValue(route.Device.Id, out int cached) ? cached : null);

    private bool MatchesOfflineCache(Route route) =>
        route.Device.SystemPercent.HasValue && OfflineLevel(route) == route.Device.SystemPercent;

    private void RememberOffline(Route route)
    {
        if (route.Device.SystemPercent is not (>= 0 and <= 100)) return;
        int level = route.Device.SystemPercent.Value;
        route.Samples.RememberCache(level, time.GetUtcNow());
        if (MatchesOfflineCache(route)) return;
        // The offline guard must keep working even when its disk cache has no slot.
        if (!Preferences.HasRoom(preferences.OfflineLevels, route.Device.Id))
        {
            route.SessionOfflineLevel = level;
            return;
        }
        route.SessionOfflineLevel = null;
        preferences.OfflineLevels[route.Device.Id] = level;
        Save();
    }

    private void Reconcile(ScanResult scan)
    {
        var seen = new HashSet<string>();
        bool remembered = false;
        // Compare old evidence before updating any peers. Otherwise the result would
        // depend on whether discovery enumerated the cable or Bluetooth first.
        if (routes.Count != 0)
        {
            // A lost removal event must retire the previous radio property, not
            // the new value that arrived in this same scan.
            foreach (var priorCable in routes.Values)
                if (priorCable.Present && priorCable.Device.IsWired && scan.ErrorFor(priorCable.Device.Link) == Failure.None &&
                    !scan.Endpoints.Any(d => d.Key == priorCable.Device.Key))
                    MarkAbsent(priorCable, Failure.None);
            foreach (var device in scan.Endpoints)
                if (device.IsWired && scan.ErrorFor(device.Link) == Failure.None &&
                    (!device.IsSystemGamepad || preferences.GamepadsEnabled) &&
                    (!routes.TryGetValue(device.Id, out var prior) || !prior.Present) &&
                    removedWhileScanning?.Any(item => item.Affects(device)) != true)
                    RecheckBoundWireless(DeviceLayout.GroupOf(device, preferences), unplugged: false);
        }
        foreach (var original in WithSelectedSlots(scan.Endpoints))
        {
            if (original.IsSystemGamepad && !preferences.GamepadsEnabled) continue;
            if (removedWhileScanning is { Count: > 0 } lost && lost.Any(item => item.Affects(original))) continue;
            if (!seen.Add(original.Id)) continue;
            routes.TryGetValue(original.Id, out var route);
            var device = original;
            if (!original.FixedReceiverRoles && original.Key is { Slot: not null, Child: null })
            {
                var token = preferences.Bindings.GetValueOrDefault(original.Id) ?? route?.Device.Key.Child;
                if (token != null) device = original with { Key = original.Key with { Child = token } };
            }
            bool replaced = route == null;
            if (route == null)
            {
                remembered |= UpgradeUsbBinding(device, scan);
                var telemetry = new Telemetry(device.FixedReceiverRoles ? null : preferences.Last.GetValueOrDefault(device.Id), time);
                route = new Route(device, telemetry) { DiscoveryId = original.Id };
                routes.Add(original.Id, route);
            }
            else
            {
                var previous = route.Device;
                // A receiver guard can arrive one scan before its vendor
                // collection. Re-run the ordinary upgrade checks once that
                // same receiver finally has a model. A guard grants nothing.
                if (previous is { Link: LinkKind.Receiver, Label: null,
                        UsbMatch: UsbMatch.LayoutMismatch or UsbMatch.Ambiguous } &&
                    device.Label != null && device.Key == previous.Key &&
                    device.ContainerHint == previous.ContainerHint && route.Samples.Last.Count == 0 &&
                    previous.Interfaces is [var oldPort, ..] && device.Interfaces is [var newPort, ..] &&
                    oldPort.Vid == newPort.Vid && oldPort.Pid == newPort.Pid && oldPort.Revision == newPort.Revision)
                    remembered |= UpgradeUsbBinding(device, scan);
                // The same interface layout can lose a verified cable match
                // when a sibling reveals another owner. Retire the old session
                // immediately, even on paths that never required a trial.
                replaced = !route.Present || previous.Name != device.Name ||
                    device.IsBluetooth && (previous.Kind == DeviceKind.Headset || device.Kind == DeviceKind.Headset) &&
                        !previous.SameHardware(device) ||
                    previous.PreviewProtocol != device.PreviewProtocol ||
                    previous.BatteryProtocol != device.BatteryProtocol || previous.UsbMatch != device.UsbMatch ||
                    (device.PreviewProtocol && (previous.AutoReadCandidate != device.AutoReadCandidate ||
                        previous.ContainerHint != device.ContainerHint ||
                        previous.Vendor != device.Vendor || previous.Kind != device.Kind || previous.Label != device.Label ||
                        previous.PollSensitive != device.PollSensitive ||
                        previous.Key != device.Key || previous.SystemPercent != device.SystemPercent)) ||
                    previous.ReceiverSlots != device.ReceiverSlots || previous.FixedReceiverRoles != device.FixedReceiverRoles ||
                    previous.ListenOnly != device.ListenOnly ||
                    previous.StandardBatteryPreview != device.StandardBatteryPreview ||
                    previous.ConfirmedIdentity != device.ConfirmedIdentity ||
                    !(previous.Interfaces ?? []).SequenceEqual(device.Interfaces ?? []);
                if (replaced) route.StopTrial(PreviewStop.Connection);
                if (replaced || previous.Connection != device.Connection)
                    Invalidate(route, device.Connection, Failure.Unavailable, rememberPrevious: device.SystemPercent == null);
                if (previous.SystemPercent != device.SystemPercent || previous.SystemCharging != device.SystemCharging ||
                    previous.DiscoveryError != device.DiscoveryError)
                {
                    // A completed property read may still refer to an older discovery snapshot.
                    if (route.Session.Running) Invalidate(route, device.Connection, Failure.Unavailable);
                    route.Poll = default;
                }
                if (device.IsBluetooth && device.Connection == LinkState.Online &&
                    (!route.Present || previous.Connection != LinkState.Online))
                    route.Session.BluetoothReturning = true;
                route.Device = device;
                route.Present = true;
            }

            route.LastSeen = time.GetTimestamp();
            if (device.PreviewProtocol || route.ReadingFingerprint != null)
                remembered |= ReconcileReading(route, replaced);
            // Catalogue matches can be remembered even if the first read was busy or the
            // mouse was asleep. Do not collect an inventory of unrelated USB peripherals.
            if (device.ReceiverSlots == 0 && device.Label != null &&
                device.Link is LinkKind.Cable or LinkKind.Receiver or LinkKind.NearLink)
                remembered |= RememberConnection(device);
            if (device.IsBluetooth && device.Connection != LinkState.Online)
            {
                RememberOffline(route);
                route.Samples.Invalidate(device.Connection,
                    device.Connection == LinkState.Offline ? Failure.Disconnected : Failure.Unavailable);
            }
        }
        if (remembered) Save();
        foreach (var pair in routes)
        {
            if (seen.Contains(pair.Key) || !pair.Value.Present) continue;
            var error = scan.ErrorFor(pair.Value.Device.Link);
            MarkAbsent(pair.Value, error);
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

    // Caller owns sync. Both the normal poll and the wake confirmation use the
    // same session, bus serialization, device cooldown and cancellation path.
    private Task StartRead(Route route, IDeviceAdapter adapter, bool fresh, Task? prior, bool onActivity = false)
    {
        // A failed GATT read retires the session. Keep this limit on the route
        // until a regular read or fresh evidence re-arms the recovery path.
        route.BluetoothWakeUsed = route.Session.BluetoothWakeRequested;
        bool returning = route.Session.BluetoothReturning || route.Session.BluetoothWakeRequested;
        route.Session.BluetoothReturning = false;
        route.Session.BluetoothReview = default;
        route.Session.BluetoothWakeRequested = false;
        // A regular read supersedes any outstanding hint. At most one activity
        // read is admitted until another normal read, even after failed I/O.
        route.Session.ActivityUsed = onActivity;
        route.Session.WakeTarget = null;
        route.Session.SlotWakePending = false;
        route.Samples.StartingRead();
        route.Session.AwaitingBatteryRead = route.Device.Link == LinkKind.BluetoothLE && route.Session.Subscription != null;
        route.Session.ReadStarted = time.GetUtcNow();
        route.Session.Running = true;
        route.LinkCooldown = new(time, TimeSpan.FromMinutes(1));
        if (route.Device.PollSensitive) route.ReadCooldown = new(time, TimeSpan.FromSeconds(12));
        var job = ReadAsync(route, route.Session, route.Device, adapter, route.UpdateNumber, fresh, prior, returning);
        Track(job);
        return job;
    }

    private async Task ReadAsync(Route route, Session active, Endpoint endpoint, IDeviceAdapter adapter, long start,
        bool fresh, Task? prior, bool returning)
    {
        var token = active.Stop.Token;
        try
        {
            if (prior != null) await prior.WaitAsync(token).ConfigureAwait(false);
            if (endpoint.ListenOnly && active.Capabilities.HasFlag(Capability.Notifications))
            {
                await SubscribeAsync(route, active, endpoint, adapter, token).ConfigureAwait(false);
                return;
            }
            var report = await runner.RunAsync(endpoint.BusId, async ct =>
            {
                CheckAdmission(route, active, token);
                // A sibling's query may have delayed this wake past another
                // link-down notification or a change of active bound mode.
                if (active.ActivityUsed && active.SlotFeed != null)
                    lock (sync)
                        if (route.UpdateNumber != start || !SlotReady(route, active) || OtherModeActive(route))
                            return null;
                return await (fresh ? adapter.ReadFreshAsync(endpoint, ct) : adapter.ReadAsync(endpoint, ct))
                    .ConfigureAwait(false);
            }, token).ConfigureAwait(false);
            if (report == null) return;
            lock (sync)
            {
                if (!IsActive(route, active)) return;
                bool disconnected = BluetoothDisconnect(route, report);
                var newer = FinishNotifications(route, active, disconnected, out var power, report);
                if (start == route.UpdateNumber || disconnected) Accept(route, report);
                // A live BAS push wins over the entire fallback broadcast.
                // Their component identifiers are not interchangeable.
                else if (newer != null && report.IsSnapshot && !report.Cells.Any(c => c.Source == Origin.BluetoothAdvert) &&
                    report.Error == Failure.None && report.State == LinkState.Online && report.IsValidUpdate(time.GetUtcNow()))
                {
                    // A completed read isn't necessarily a newer sample. Keep ties with the
                    // pushed level, but an explicit withdrawal wins a same-time tie.
                    var other = report.Cells.Where(c => !newer.TryGetValue(c.Part, out var at) ||
                        c.Source == Origin.Gatt && c.SampledAt > at).ToArray();
                    var missing = report.Absent.Where(a => !newer.TryGetValue(a.Part, out var at) ||
                        a.ObservedAt >= at).ToArray();
                    if (other.Length != 0 || missing.Length != 0)
                        Accept(route, report with { Cells = other, Absent = missing, IsSnapshot = false });
                    // Even if every returned value lost a race to a notification,
                    // the full read still tells us which other parts went missing.
                    if (endpoint.Link == LinkKind.BluetoothLE &&
                        route.Samples.CompleteConcurrentSnapshot(report, time.GetUtcNow(), newer) is { } outcome)
                        ScheduleAfterRead(route, outcome, LinkState.Online);
                    chargeReminders.EndInterruptedParts(route.Device.Id, route.Samples);
                }
                FinishPower(route, active, power);
                if (returning) ScheduleBluetoothReview(route);
                if (active.Subscription != null) active.SnapshotDeadline = route.Poll;
            }
            Changed?.Invoke();
            if (IsSlotted(endpoint) && !active.TriedSlotFeed && adapter is IReceiverSlotEvents events &&
                report.Error is Failure.None or Failure.Disconnected or Failure.Timeout or Failure.Pending)
                await AttachSlotFeedAsync(route, active, events, token).ConfigureAwait(false);
            if (report.State == LinkState.Online &&
                (report.Error is Failure.None or Failure.Unsupported ||
                    report.DirectReadError == Failure.Unsupported && IEarbudBatterySource.CanRead(endpoint)) &&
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
                FinishNotifications(route, active, reason == Failure.Disconnected, out var power);
                // A missing optional notification service must not invalidate a valid system property.
                if (route.UpdateNumber == start || endpoint.IsBluetooth && reason == Failure.Disconnected)
                    Accept(route, Observation.Fault(reason,
                        reason == Failure.Timeout ? LinkState.NoResponse : LinkState.Unknown));
                FinishPower(route, active, power);
                if (returning) ScheduleBluetoothReview(route);
                if (active.Subscription != null) active.SnapshotDeadline = route.Poll;
            }
            Fault?.Invoke(reason);
            Changed?.Invoke();
        }
        finally
        {
            lock (sync) active.Running = false;
        }
    }

    // Recheck after waiting for the receiver lock. A handoff invalidates several routes under one state lock.
    private void CheckAdmission(Route route, Session active, CancellationToken token)
    {
        lock (sync)
        {
            if (!IsActive(route, active)) throw new OperationCanceledException(token);
            if (route.Device.PreviewProtocol && automaticReadReady != null && !ReadingReady(route))
                throw new DeviceException(Failure.PreviewDisabled);
        }
    }

    private bool IsActive(Route route, Session active) =>
        !disposed && !suspended && route.Session == active && route.Present && !Paused(route);

    private static bool BluetoothDisconnect(Route route, Observation report) =>
        route.Device.IsBluetooth && (report.State == LinkState.Offline || report.Error == Failure.Disconnected);

    private void Accept(Route route, Observation report)
    {
        // A manually repeated refresh can fall into the passive scanner's
        // quiet interval. Keep the original age and reminder state. Neither
        // a failed scan nor a previous connection may be reused here.
        if (report is { Error: Failure.Pending, State: LinkState.Online, Cells.Count: 0 } &&
            IEarbudBatterySource.CanRead(route.Device) && route.Samples.HasLiveBroadcast)
        {
            if (route.Poll.Due) SetDue(route, Failure.Pending);
            return;
        }
        if (BluetoothDisconnect(route, report))
        {
            // A direct GATT disconnect can precede Windows enumeration by several
            // scans. Invalidate the subscription and cache as for a removal, but
            // preserve normal backoff while Windows still reports the endpoint.
            int failures = route.Failures;
            Invalidate(route, LinkState.Offline, Failure.Disconnected);
            route.Failures = failures;
            ScheduleAfterRead(route, Failure.Disconnected, LinkState.Offline);
            return;
        }
        if (report.Status is { } status)
        {
            // Power-only notifications never refresh a level or postpone a poll.
            var received = time.GetUtcNow();
            if (route.Device.Link == LinkKind.BluetoothLE && report.IsValidUpdate(received) &&
                route.Samples.ApplyStatus(status, received))
            {
                chargeReminders.EndInterruptedParts(route.Device.Id, route.Samples);
                if (status.Charge is ChargeState.Charging or ChargeState.Full && ReviewSample(route)) Save();
            }
            return;
        }
        route.UpdateNumber++;
        if (report.Absent.Count != 0 && route.Device.Link != LinkKind.BluetoothLE)
            report = Observation.Fault(Failure.InvalidReport);
        var now = time.GetUtcNow();
        bool rebound = false;
        bool changed = false;
        if (route.Device.FixedReceiverRoles && report.State == LinkState.Online && report.Error == Failure.None)
        {
            // Re-pairing within a session is a change of owner. A model is
            // useful for the current label but not for durable identity.
            if (report.ReportedModel is not { Length: > 0 and <= 80 } model ||
                report.ReportedKind != (route.Device.Key.Slot == 1 ? DeviceKind.Keyboard : DeviceKind.Mouse) ||
                report.BindingToken != null || !report.HasValidCells(now))
                report = Observation.Fault(Failure.InvalidReport);
            else if (route.Session.SlotModel is { } previous && previous != model)
            {
                route.StopTrial(PreviewStop.Connection);
                route.Samples = new Telemetry(null, time);
                route.Session.ReportedKind = null;
                route.Session.SlotModel = null;
                report = Observation.Fault(Failure.PreviewDisabled);
            }
            else route.Session.SlotModel = model;
        }
        if (route.Device.Key.Slot.HasValue && report.State == LinkState.Online && report.Error == Failure.None &&
            report.BindingToken is { } child && route.Device.Key.Child != child)
        {
            if (route.ReadingFingerprint != null || child.Length != 32 || !child.All(char.IsAsciiHexDigit) || !report.HasValidCells(now))
                report = Observation.Fault(Failure.InvalidReport);
            else
            {
                chargeReminders.EndChannel(route.Device.Id);
                route.Session.ResolvedPlaceholder = false;
                if (Preferences.HasRoom(preferences.Bindings, route.DiscoveryId))
                {
                    // A full history table cannot prove that the receiver is unused,
                    // even if the last stored preferences contain no entry for it.
                    if (route.Samples.Last.Count == 0 && preferences.Last.Count < Preferences.DeviceLimit)
                        route.Session.ResolvedPlaceholder = ResolveFirstOwner(route.Device, child);
                    preferences.Bindings[route.DiscoveryId] = child;
                    changed = true;
                }
                route.SessionOfflineLevel = null;
                bool changedOwner = route.Device.ReceiverSlots > 0 && route.Device.Key.Child != null;
                route.Device = route.Device with { Key = route.Device.Key with { Child = child } };
                route.Samples = new Telemetry(preferences.Last.GetValueOrDefault(route.Device.Id), time);
                route.Session.Extra = null;
                route.Session.ReportedKind = null;
                if (changedOwner)
                {
                    route.StopTrial(PreviewStop.Connection);
                    Track(DetachSlotFeed(route.Session, route.Device.BusId));
                    report = Observation.Fault(Failure.PreviewDisabled);
                }
                rebound = true;
            }
        }
        if (route.Device.ReceiverSlots > 0 && report.State == LinkState.Online && report.Error == Failure.None &&
            report.HasValidCells(now)) route.Session.ReportedKind = report.ReportedKind;
        UpdateLinkWatch(route, report);
        bool stored = route.Samples.Apply(report, now, route.Device.SystemPercent, OfflineLevel(route));
        // This describes only the latest read, never a persisted device failure.
        route.Session.DirectReadError = report.DirectReadError;
        chargeReminders.EndInterruptedParts(route.Device.Id, route.Samples);
        if (stored)
        {
            route.BluetoothWakeUsed = false;
            route.Session.ActivityUsed = false;
            route.Session.SlotOffline = false;
            route.SessionOfflineLevel = null;
            changed |= preferences.OfflineLevels.Remove(route.Device.Id);
            // A level report can carry the only charging transition between UI renders.
            // Persist any quiet or rearm changes with the sample, without a second write.
            if (!route.Device.FixedReceiverRoles) changed |= ReviewSample(route);
        }
        ScheduleAfterRead(route, route.Samples.Error, report.State);
        if (!route.Device.FixedReceiverRoles && (stored || rebound))
        {
            if (Preferences.HasRoom(preferences.Last, route.Device.Id))
            {
                preferences.Last[route.Device.Id] = route.Samples.Last;
                changed = true;
            }
            if (route.Device.ReceiverSlots == 0 || route.Device.Key.Child != null)
                changed |= RememberConnection(DisplayEndpoint(route));
            if (changed) Save();
        }
    }

    private void ScheduleAfterRead(Route route, Failure error, LinkState state)
    {
        if (error != Failure.None || state != LinkState.Online)
            chargeReminders.EndChannel(route.Device.Id);
        route.Failures = error is Failure.None or Failure.Cached ? 0 : Math.Min(route.Failures + 1, 10);
        SetDue(route, error);
        CheckReadingFailure(route, error);
    }

    private void SetDue(Route route, Failure error)
    {
        if (route.Session.Subscription is IStatusSubscription)
        {
            route.Poll = PollDelay.Disabled;
            return;
        }
        if (error == Failure.None && route.Samples.HasPendingZero) error = Failure.Pending;
        var span = route.Samples.NeedsWakeConfirmation
            ? TimeSpan.FromSeconds(7)
            : PollPolicy.Next(route.Device, error, route.Failures,
                route.Session.Subscription is not null and not IBatteryLevelSubscription { CoversAllLevels: false } &&
                !route.Samples.HasLiveBroadcast);
        route.Poll = new(time, span);
    }

    private Task Invalidate(Route route, LinkState state, Failure reason, bool rememberPrevious = true)
    {
        chargeReminders.EndChannel(route.Device.Id);
        if (state == LinkState.Offline && rememberPrevious) RememberOffline(route);
        var previous = route.Session;
        route.Session = new Session();
        if (route.Device.FixedReceiverRoles) route.Samples = new Telemetry(null, time);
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
            // Propagate the session stop before returning from a removal. Otherwise a late
            // link reply could start the battery command before the cancellation relay runs.
            // Only QueryRunner and internal waits see this token. Native callbacks remain
            // isolated on QueryRunner's separate, asynchronously cancelled I/O token.
            previous.Stop.Cancel();
            if (previous.SlotFeed != null) await DetachSlotFeed(previous, bus).ConfigureAwait(false);
            // Enqueue teardown before another session can subscribe. A late CCCD disable would silence it.
            if (previous.Subscription is { } lease)
                await CloseSubscriptionAsync(bus, lease).ConfigureAwait(false);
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
