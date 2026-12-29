using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // A route survives a disconnect. Transport resources, subscriptions and
    // pending work belong to one session and must never survive its replacement.
    private sealed class Session
    {
        private static long nextPreviewId;
        public long TransportId { get; } = Interlocked.Increment(ref nextPreviewId);
        public long PreviewId { get; private set; } = Interlocked.Increment(ref nextPreviewId);
        public void ExpirePreview() => PreviewId = Interlocked.Increment(ref nextPreviewId);
        public CancellationTokenSource Stop { get; } = new();
        public bool Running;
        public bool CheckedPhysicalIdentity;
        public BatterySessionHint? ReadHint;
        public bool ReadingDetails;
        public bool CheckedHeadsetService;
        public bool BluetoothWakeRequested;
        public bool BluetoothReturning;
        public PollDelay BluetoothReview;
        public PollDelay EarbudPanelCooldown;
        public Failure DirectReadError;
        public bool ResolvedPlaceholder;
        public IDeviceAdapter? Adapter;
        public bool AdapterConflict;
        public ReadStage ReadStage;
        public DeviceKind? ReportedKind;
        public string? SlotModel;
        public Capability Capabilities;
        public DeviceFeatures? Extra;
        public Registration? Registration;
        public IAsyncDisposable? Subscription;
        public int RetryCount;
        public NotificationBuffer? PendingNotifications;
        public bool AwaitingBatteryRead;
        public DateTimeOffset ReadStarted;
        public PollDelay SnapshotDeadline;
        public LinkWatch? Watch;
        public bool ActivityUsed;
        public ReceiverWakeTarget? WakeTarget;
        public PollDelay WakeDelay;
        public PollDelay WakeExpiry;
        public SlotFeed? SlotFeed;
        public bool TriedSlotFeed;
        public bool SlotWakePending;
        public bool SlotOffline;
        public PollDelay SlotWakeCooldown;
        public PollDelay SlotRetry;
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
        public bool SessionDelay { get; private set; }
        public PollDelay ReadCooldown
        {
            get;
            set { field = value; SessionDelay = false; }
        }
        public void DelaySession(PollDelay delay)
        {
            ReadCooldown = delay;
            SessionDelay = true;
        }
        public bool PreviewEnabled;
        public string? ReadingFingerprint;
        public ReadingMode Mode;
        private bool Managed => Mode is ReadingMode.Automatic or ReadingMode.Remembered &&
            PreviewEnabled && Device.AutoReadCandidate;
        public bool ActivityOnly => Managed && Device.AutomaticTrigger == AutomaticReadTrigger.Activity;
        public bool PushOnly => Managed && Device.AutomaticTrigger == AutomaticReadTrigger.Push;
        // All managed requests need the transport's mailbox check. Only some
        // protocols change their actual transaction when a trial is remembered.
        public bool ChangesAutomaticRequest => Managed && (PushOnly || ActivityOnly || Device.FamilyMatch ||
            Device.Method == BatteryMethod.StatusSequence || ReviewedStatusCable(Device));
        public Endpoint ReadEndpoint => PushOnly
            ? Device with { ListenOnly = true, Method = BatteryMethod.PassiveReport, AutomaticRead = true }
            : Managed && !Device.ListenOnly ? Device with { AutomaticRead = true } : Device;
        public int ReadingErrors;
        public PreviewStop InterruptedBy;
        public void StopTrial(PreviewStop reason)
        {
            if (PreviewEnabled) InterruptedBy = reason;
            PreviewEnabled = false;
        }
        public int Failures;
        public PollDelay Poll;
        public PollDelay Transition;
        public string? PhysicalIdentity;
        public DeviceKind? VerifiedKind;
        public long UpdateNumber;
        public int? SessionOfflineLevel;
        public bool BluetoothWakeUsed;
        public PollDelay BluetoothReviewCooldown;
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
        if (changed) PublishChange();
    }

    private void MarkAbsent(Route route, Failure error)
    {
        // Busy and poll-sensitive locks survive unplugging. Reset only a
        // temporary communication delay, independent of the last UI error.
        if (error == Failure.None && !route.Device.PollSensitive)
        {
            if (route.SessionDelay) route.ReadCooldown = default;
            route.ReadingErrors = 0;
        }
        if (error == Failure.None && route.Present) MarkTransition(route);
        route.Present = false;
        route.StopTrial(PreviewStop.Connection);
        Invalidate(route, error == Failure.None ? LinkState.Offline : LinkState.Unknown,
            error == Failure.None ? Failure.Disconnected : error);
        if (route.Device.IsWired && error == Failure.None)
            RecheckBoundWireless(Group(route), unplugged: true);
    }

    private void MarkTransition(Route route) => route.Transition = new(time, TimeSpan.FromSeconds(90));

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
