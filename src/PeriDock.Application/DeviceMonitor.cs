using PeriDock.Application.DeviceEngine;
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
    private readonly object sync = new();
    private readonly Dictionary<string, Route> routes = [];
    private readonly HashSet<Task> pending = [];
    private readonly Dictionary<string, long> releasedBuses = [];
    private long nextHandoff;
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
    public event Action<SnapshotReason>? SnapshotRequested;

    private void PublishChange(SnapshotReason reason = SnapshotReason.Monitoring)
    {
        SnapshotRequested?.Invoke(reason);
        Changed?.Invoke();
    }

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
        DesktopSettings = new(CommitDesktopChange);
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
                var released = releasedBuses.TryGetValue(r.Device.BusId, out long handoff);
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
                    ActivityProblem = ActivityProblem(r),
                    ActivityCooling = r.ActivityOnly && r.Present && !view.Paused && view.Current.Count == 0 &&
                        !r.Session.Running && r.Session.WakeTarget == null &&
                        (!r.ReadCooldown.Due || !r.Poll.Due && r.Poll.Remaining != TimeSpan.MaxValue),
                    ReceiverReportsOffline = r.Present && (r.Session.Watch?.Link.Online == false || r.Session.SlotOffline) &&
                        view is { State: LinkState.Offline, Error: Failure.Disconnected },
                    DirectReadError = r.Present && view.CanUseReadings && view.Current is [{ Value.Source: Origin.Windows }]
                        ? r.Session.DirectReadError : Failure.None,
                    ResolvedPlaceholder = r.Session.ResolvedPlaceholder,
                    BusReleased = released, Handoff = handoff,
                    AdapterConflict = r.Present && r.Session.AdapterConflict,
                    ReadStage = r.Present && !view.Paused ? r.Session.ReadStage : ReadStage.Unknown,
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
    private bool Paused(Route route) => preferences.For(Group(route)).Paused || releasedBuses.ContainsKey(route.Device.BusId);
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
        List<Task>? jobs = null;
        int? initialWatch;
        ReadPlan plan = default;
        try
        {
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return default;
                removedWhileScanning = [];
                inventoryReady = false;
                initialWatch = automaticReadReady?.Invoke() == true ? watchGeneration : null;
            }
            var scan = DiscoveryBatch.Normalize(await discovery.ScanAsync(token).ConfigureAwait(false));
            lock (sync)
            {
                if (disposed || suspended || epoch != generation) return default;
                BluetoothError = scan.CombinedBluetoothError;
                UsbError = scan.UsbError;
                GamepadError = preferences.GamepadsEnabled ? scan.GamepadError : Failure.None;
                // A watcher becoming ready midway cannot vouch for the first half of a scan.
                readingInventoryReady = initialWatch == watchGeneration && automaticReadReady?.Invoke() == true;
                Reconcile(scan);
                foreach (var route in routes.Values) DiscardAmbiguousPreview(route);
                if (UsbError == Failure.None) RecordUsbRemovals();
                else originalUsb = null;
                inventoryReady = true;
                plan = PlanReads(force, only, channel);
            }

            if (plan.Candidates is { } candidates)
            {
                ResolveMatches(candidates, token);
                lock (sync)
                {
                    if (disposed || suspended || epoch != generation) return default;
                    jobs = [];
                    CommitMatches(candidates, only, jobs);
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
                ForgetUnitEvidence();
                foreach (var route in routes.Values) Invalidate(route, LinkState.Unknown, failure);
            }
            Fault?.Invoke(failure);
        }
        finally
        {
            try
            {
                lock (sync)
                {
                    removedWhileScanning = null;
                    if (pendingIdentityReview && epoch == generation) ReviewIdentities();
                }
            }
            finally { scanning.Release(); }
        }
        PublishChange();
        if (jobs is { Count: > 0 }) await Task.WhenAll(jobs).ConfigureAwait(false);
        return new(!token.IsCancellationRequested, plan.Cooling, plan.Running) { Protection = plan.Protection };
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
        var target = route.ReadEndpoint;
        // Hide a stale property only on the copy for this passive read.
        // Keep the actual Windows snapshot for cache and evidence checks.
        if (NeedsPassiveEarbudFallback(route))
            target = target with { SystemPercent = null, SystemCharging = null };
        if (target.Link == LinkKind.Cable && route.ChangesAutomaticRequest)
            route.ReadCooldown = new(time, TimeSpan.FromSeconds(15));
        if (route.ActivityOnly && onActivity) target = target with { RespondingToInput = true };
        if (route.Session.CheckedPhysicalIdentity) target = target with { SkipPhysicalIdentityProbe = true };
        if (target is { Link: LinkKind.Cable, AutoReadCandidate: true, StandardBatteryPreview: false } &&
            route.Mode is ReadingMode.Automatic or ReadingMode.Remembered && preferences.AutomaticReading &&
            route.ReadingFingerprint is { } stamp && target.Interfaces?.Any(p => p.BatteryFeature != null) == true)
        {
            var standard = preferences.Last.GetValueOrDefault(target.Id) is
                [{ Value.Source: Origin.StandardHid, StandardCableFingerprint: { } saved }] && saved == stamp;
            target = target with { CablePlan = standard ? CableReadPlan.StandardFirst : CableReadPlan.CatalogFirst };
        }
        if (target is { PreviewProtocol: true, Method: BatteryMethod.StatusSequence, ReceiverSlots: <= 1 })
            target = target with { ReadSessionHint = route.Session.ReadHint ??= new() };
        var job = ReadAsync(route, route.Session, target, adapter, route.UpdateNumber, fresh, prior, returning);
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
            if (endpoint.ListenOnly && (active.Capabilities.HasFlag(Capability.Notifications) ||
                endpoint.AutomaticTrigger == AutomaticReadTrigger.Push))
            {
                await SubscribeAsync(route, active, endpoint, adapter, token).ConfigureAwait(false);
                return;
            }
            var report = await runner.RunAsync(endpoint.BusId, async ct =>
            {
                CheckAdmission(route, active, token);
                if (endpoint.AutomaticTrigger == AutomaticReadTrigger.Activity)
                    lock (sync)
                        if (route.ActivityOnly && (!active.ActivityUsed || active.WakeExpiry.Due ||
                            OtherModeActive(route) || route.UpdateNumber != start)) return null;
                // A sibling's query can delay a scheduled or forced read too.
                // A newer link-down event cancels the obsolete request before I/O.
                if (active.SlotFeed != null)
                    lock (sync)
                        if (route.UpdateNumber != start || !SlotReady(route, active) ||
                            active.ActivityUsed && OtherModeActive(route))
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
                else if (newer != null && report.IsSnapshot && report.IsValidUpdate(time.GetUtcNow()) &&
                    report.Cells is not [{ Source: Origin.BluetoothAdvert }, ..])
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
            PublishChange();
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
                        reason == Failure.Timeout ? LinkState.NoResponse : LinkState.Unknown) with
                    { Stage = ex is DeviceException device ? device.Stage : ReadStage.Unknown });
                FinishPower(route, active, power);
                if (returning) ScheduleBluetoothReview(route);
                if (active.Subscription != null) active.SnapshotDeadline = route.Poll;
            }
            Fault?.Invoke(reason);
            PublishChange();
        }
        finally
        {
            bool joined = false;
            lock (sync)
            {
                active.Running = false;
                if (pendingIdentityReview && IsActive(route, active)) joined = ReviewIdentities();
            }
            if (joined) PublishChange();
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
            IEarbudBatterySource.CanReceive(route.Device) && (route.Samples.HasLiveBroadcast || route.Samples.UnverifiedPreview != null))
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
            if (route.Samples.HasLiveEvidence) MarkTransition(route);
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
        var now = time.GetUtcNow();
        report = ReportAdmission.Validate(route.Device, report, now);
        bool rebound = false;
        bool changed = false;
        if (route.Device.FixedReceiverRoles && report.State == LinkState.Online && report.Error == Failure.None)
        {
            // Re-pairing within a session is a change of owner. A model is
            // useful for the current label but not for durable identity.
            if (report.ReportedModel is not { Length: > 0 and <= 80 } model ||
                report.ReportedKind != (route.Device.Key.Slot == 1 ? DeviceKind.Keyboard : DeviceKind.Mouse) ||
                report.Cells is not [{ Source: Origin.VendorHid }, ..])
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
        if (route.ActivityOnly && SingleMouseSlot(route.Device) &&
            report is { State: LinkState.Online, Error: Failure.None } &&
            (report.BindingToken == null || report.ReportedKind != DeviceKind.Mouse ||
             route.Device.Key.Child != null && route.Device.Key.Child != report.BindingToken))
            report = Observation.Fault(Failure.InvalidReport);
        if (route.Device.Key.Slot.HasValue && report.State == LinkState.Online && report.Error == Failure.None &&
            report.BindingToken is { } child && route.Device.Key.Child != child)
        {
            if (route.ReadingFingerprint != null && !SingleMouseSlot(route.Device))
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
                if (changedOwner) changed |= CheckAutomaticPair(route.Device, null);
                route.PhysicalIdentity = null;
                route.VerifiedKind = null;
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
            report.Cells.Count != 0) route.Session.ReportedKind = report.ReportedKind;
        UpdateLinkWatch(route, report);
        if (route.Device.Link == LinkKind.Receiver &&
            (route.Samples.HasLiveEvidence && report.Error == Failure.Disconnected ||
             route.Samples.Error == Failure.Disconnected && report is { State: LinkState.Online, Error: Failure.None, Cells.Count: > 0 }))
            MarkTransition(route);
        bool stored = route.Samples.Apply(report, now, route.Device.SystemPercent, OfflineLevel(route));
        if (report.NearbyEarbuds != null) DiscardAmbiguousPreview(route);
        route.Session.ReadStage = stored ? ReadStage.Complete :
            report.Stage != ReadStage.Unknown ? report.Stage :
            route.Samples.Error == Failure.InvalidReport ? ReadStage.Decode :
            route.Device.ListenOnly || route.PushOnly ? ReadStage.Subscription : ReadStage.Unknown;
        // This describes only the latest read, never a persisted device failure.
        route.Session.DirectReadError = report.DirectReadError;
        chargeReminders.EndInterruptedParts(route.Device.Id, route.Samples);
        if (stored)
        {
            ObserveIdentity(route, report);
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
                var latest = route.Samples.Last;
                preferences.Last[route.Device.Id] = route.Device is { Link: LinkKind.Cable, StandardBatteryPreview: false } &&
                    latest is [{ Value.Source: Origin.StandardHid } cell] &&
                    route.Mode is ReadingMode.Automatic or ReadingMode.Remembered
                    ? [cell with { StandardCableFingerprint = route.ReadingFingerprint }] : latest;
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
        if (IsSlotted(route.Device) && !route.Device.FixedReceiverRoles)
        {
            // A manual refresh may retry silence once. Further retries only
            // cool this child, never a sibling or a verified online event.
            route.Session.SlotRetry = error switch
            {
                Failure.Busy or Failure.AccessDenied => new(time, TimeSpan.FromSeconds(30)),
                Failure.Timeout or Failure.Unavailable or Failure.Disconnected or Failure.Pending
                    when route.Failures >= 2 => new(time, TimeSpan.FromSeconds(route.Failures == 2 ? 10 : 30)),
                _ => default
            };
        }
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
        // Discovery describes a receiver. Its individually identified children
        // can have different polling intervals, even on the same USB bus.
        var source = IsSlotted(route.Device) && route.Device.Key.Child != null &&
            route.Session.ReportedKind == DeviceKind.Keyboard
            ? route.Device with { Kind = DeviceKind.Keyboard } : route.Device;
        var span = route.Samples.NeedsWakeConfirmation
            ? TimeSpan.FromSeconds(7)
            : PollPolicy.Next(source, error, route.Failures,
                route.Session.Subscription is not null and not IBatteryLevelSubscription { CoversAllLevels: false } &&
                !route.Samples.HasLiveBroadcast);
        // A verified HID++ read takes several exchanges. Limit the whole
        // sequence, including empty replies and wake confirmations.
        if (route.ActivityOnly && SingleMouseSlot(route.Device) && span < TimeSpan.FromMinutes(5))
            span = TimeSpan.FromMinutes(5);
        if (route.ActivityOnly && route.Device.Kind == DeviceKind.Keyboard && span < TimeSpan.FromMinutes(15))
            span = TimeSpan.FromMinutes(15);
        route.Poll = new(time, PassiveEarbudInterval(route, error, span));
    }
}
