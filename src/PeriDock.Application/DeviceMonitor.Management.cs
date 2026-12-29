using PeriDock.Application.Services;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Application;

// Capture the displayed action, including its direction, before the UI hands it to the monitor.
// A device ID alone cannot distinguish two connections at the same USB path.
public readonly record struct PreviewIntent(string Group, string Channel, long Session, bool Enable, int Slot)
{
    public bool Remember { get; init; }
    internal bool Other { get; init; }

    public static IEnumerable<PreviewIntent> OtherStops(DeviceCard card)
    {
        foreach (var channel in card.Channels)
        {
            var device = channel.Device;
            if (device.Id == card.Device.Id || !channel.Discovered || !device.PreviewProtocol ||
                !channel.PreviewEnabled && channel.ReadingMode is not (ReadingMode.Remembered or ReadingMode.Automatic))
                continue;
            int slot = device.ReceiverSlots >= 2 ? device.Key.Slot ?? 0 : 0;
            yield return new(card.Id, device.Id, channel.PreviewSession, false, slot) { Other = true };
        }
    }

    // The displayed reading may come from Bluetooth even while a USB
    // interface is still present. Expose only explicitly addressable members.
    // Multi-slot trials, ambiguous layouts and unidentified children must go
    // through the existing dedicated selector.
    public static IEnumerable<PreviewIntent> OtherStarts(DeviceCard card)
    {
        if (card.Options.Paused) yield break;
        foreach (var channel in card.Channels)
        {
            var device = channel.Device;
            if (device.Id == card.Device.Id || !channel.Discovered || channel.Paused || channel.BusReleased ||
                channel.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered ||
                device is not { PreviewProtocol: true, ReceiverSlots: 0, FixedReceiverRoles: false,
                    DiscoveryError: Failure.None, Connection: LinkState.Online or LinkState.Unknown } ||
                device.UsbMatch != UsbMatch.Preview && !(device.StandardBatteryPreview && device.UsbMatch == UsbMatch.Unknown))
                continue;
            var action = new PreviewIntent(card.Id, device.Id, channel.PreviewSession, true, 0) { Other = true };
            if (!channel.PreviewEnabled) yield return action;
            if (channel.CanRememberReading) yield return action with { Remember = true };
        }
    }

    public static PreviewIntent From(DeviceCard card, int slot = 0)
    {
        bool enabled = slot == 0 ? card.Active.PreviewEnabled || card.Active.ReadingMode is ReadingMode.Remembered or ReadingMode.Automatic
            : (card.Active.EnabledSlots & 1 << (slot - 1)) != 0;
        return new(card.Id, card.Device.Id, card.Active.PreviewSession, !enabled, slot);
    }
}

public sealed partial class DeviceMonitor
{
    // A user opening the panel may have just woken a sleeping mouse or opened
    // a headset case. Keep ordinary polling and explicit radio requests separate.
    public bool RequestVisibleLinkChecks()
    {
        lock (sync)
        {
            if (suspended || disposed) return false;
            var snapshot = Capture();
            bool requested = false;
            foreach (var card in snapshot.Cards)
            {
                if (card.Device.Link == LinkKind.Bluetooth)
                {
                    requested |= RequestVisibleEarbudCheck(card);
                    continue;
                }
                if (card.Paused || card.Options.Hidden || card.Device.PreviewProtocol ||
                    card.Device.Link != LinkKind.Receiver || card.Active.State != LinkState.Offline ||
                    card.Active.Error != Failure.Disconnected) continue;
                var route = routes.Values.FirstOrDefault(r => r.Device.Id == card.Device.Id);
                if (route == null || !route.Present || route.Session.Running || !route.Poll.Scheduled ||
                    !route.LinkCooldown.Due) continue;
                route.Poll = default;
                requested = true;
            }
            return requested;
        }
    }

    public void Configure(string id, DeviceSettings value)
    {
        if (!value.IsValid) throw new ArgumentException("Invalid device settings.", nameof(value));
        SnapshotReason reason;
        lock (sync) reason = StoreDeviceLocked(id, value);
        PublishChange(reason);
    }

    private SnapshotReason StoreDeviceLocked(string id, DeviceSettings value)
    {
        var previous = preferences.For(id);
        bool presentationOnly = DesktopPreferences.PresentationOnly(previous, value);
        bool toggle = previous.Paused != value.Paused;
        preferences.SetDevice(id, value);
        if (toggle || previous.ChargeTarget != value.ChargeTarget)
            foreach (var route in routes.Values.Where(r => Group(r) == id))
            {
                if (toggle) Invalidate(route, LinkState.Unknown, Failure.Unavailable);
                else chargeReminders.EndChannel(route.Device.Id);
            }
        Save();
        return presentationOnly ? SnapshotReason.Presentation : SnapshotReason.Monitoring;
    }

    public bool TryEditDevice(string id, DeviceEdit edit)
    {
        SnapshotReason reason;
        lock (sync)
        {
            if (disposed || !routes.Values.Any(r => Group(r) == id && DisplayRoute(r))) return false;
            var live = preferences.For(id);
            if (edit.Apply(live) is not { IsValid: true } updated) return false;
            if (live == updated) return true;
            reason = StoreDeviceLocked(id, updated);
        }
        PublishChange(reason);
        return true;
    }

    // Pinning from the hidden section must expose exactly one complete snapshot.
    public bool TryTogglePin(DeviceCard shown)
    {
        lock (sync)
        {
            string id = shown.Id;
            if (disposed || !routes.Values.Any(r => Group(r) == id && DisplayRoute(r)) ||
                (preferences.Pinned == id) != shown.Pinned) return false;
            var live = preferences.For(id);
            if (live.Hidden != shown.Options.Hidden) return false;
            if (live.Hidden) preferences.SetDevice(id, live with { Hidden = false });
            preferences = preferences with { Pinned = shown.Pinned ? null : id };
            Save();
        }
        PublishChange(SnapshotReason.Presentation);
        return true;
    }

    // A stale click must never toggle the new connection. Re-evaluate the active
    // member using the same rules as the UI, under the same lock as the mutation.
    public string? ApplyPreview(PreviewIntent intent) => intent.Slot == 0
        ? SetPreview(intent.Channel, intent.Enable, intent)
        : SetReceiverSlot(intent.Channel, intent.Slot, intent.Enable, intent);

    private bool IsCurrentPreview(PreviewIntent intent)
    {
        if (intent.Session == 0) return false;
        foreach (var card in Capture().Cards)
        {
            if (card.Id != intent.Group) continue;
            if (intent.Other)
                return (intent.Enable ? PreviewIntent.OtherStarts(card) : PreviewIntent.OtherStops(card)).Contains(intent);
            if (!card.Active.Discovered || !card.Device.PreviewProtocol) return false;
            if (intent.Remember)
                return intent.Slot == 0 && card.Active.CanRememberReading &&
                    (PreviewIntent.From(card) with { Enable = true, Remember = true }) == intent;
            bool multi = card.Device.ReceiverSlots is >= 2 and <= 6;
            return multi == (intent.Slot != 0) && intent.Slot <= card.Device.ReceiverSlots &&
                PreviewIntent.From(card, intent.Slot) == intent;
        }
        return false;
    }

    public void SetPreview(string deviceId, bool enabled) => SetPreview(deviceId, enabled, null);

    private string? SetPreview(string deviceId, bool enabled, PreviewIntent? expected)
    {
        string group;
        lock (sync)
        {
            var route = routes.Values.FirstOrDefault(r => r.Present && r.Device.Id == deviceId);
            bool remember = expected is { Remember: true };
            if (disposed || route?.Device.PreviewProtocol != true ||
                route.PreviewEnabled == enabled && !remember &&
                    (enabled || route.Mode is not (ReadingMode.Remembered or ReadingMode.Automatic)) ||
                (enabled && (suspended || Paused(route))) ||
                expected is { } intent && !IsCurrentPreview(intent)) return null;
            if (!ApplyReadingChoice(route, enabled, remember)) return null;
            group = Group(route);
        }
        PublishChange();
        return group;
    }

    // A failed HID watcher leaves a gap in which a same-path replacement cannot be ruled out.
    public void RevokePreviews()
    {
        bool changed = false;
        lock (sync)
        {
            if (disposed) return;
            readingInventoryReady = false;
            watchGeneration++;
            ForgetUnitEvidence();
            foreach (var route in routes.Values)
            {
                if (!route.PreviewEnabled)
                {
                    if (!route.Present || !route.Device.PreviewProtocol) continue;
                    // An unapproved same-path replacement is just as ambiguous.
                    // Expire stale start buttons without touching the hardware.
                    route.Session.ExpirePreview();
                    changed = true;
                    continue;
                }
                route.StopTrial(PreviewStop.Watcher);
                Invalidate(route, LinkState.Unknown, Failure.PreviewDisabled);
                changed = true;
            }
        }
        if (changed) PublishChange();
    }

    // Extra details are strictly on demand. An unsupported optional field cannot replace valid battery telemetry.
    public Task<Failure> ReadFeaturesAsync(string channelId) => ReadFeaturesAsync(channelId, null);

    public Task<Failure> ReadFeaturesAsync(ChannelView expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return ReadFeaturesAsync(expected.Device.Id, expected);
    }

    private Task<Failure> ReadFeaturesAsync(string channelId, ChannelView? expected)
    {
        lock (sync)
        {
            var route = routes.Values.FirstOrDefault(r => r.Device.Id == channelId);
            if (route == null || !IsActive(route, route.Session) ||
                route.Samples.View(route.Device, false, time.GetUtcNow()).State != LinkState.Online)
                return Task.FromResult(Failure.Disconnected);
            var active = route.Session;
            if (expected != null && (expected.TransportSession != active.TransportId ||
                expected.PreviewSession != PreviewState(route).Session || !expected.Discovered ||
                expected.Paused || expected.BusReleased || expected.State != LinkState.Online ||
                !expected.Device.SameHardware(DisplayEndpoint(route))))
                return Task.FromResult(Failure.Disconnected);
            if (active.Adapter is null || !active.Capabilities.HasFlag(Capability.Firmware))
                return Task.FromResult(Failure.Unsupported);
            if (active.ReadingDetails) return Task.FromResult(Failure.Busy);
            active.ReadingDetails = true;
            var task = RequestFeaturesAsync(route, route.Device, active, active.Adapter);
            Track(task);
            return task;
        }
    }

    private async Task<Failure> RequestFeaturesAsync(Route route, Endpoint endpoint, Session active, IDeviceAdapter adapter)
    {
        var token = active.Stop.Token;
        try
        {
            var features = await runner.RunAsync(endpoint.BusId, ct =>
            {
                CheckAdmission(route, active, token);
                return adapter.ReadFeaturesAsync(endpoint, ct);
            }, token).ConfigureAwait(false);
            lock (sync)
            {
                if (!IsActive(route, active)) return Failure.Disconnected;
                if (features == null) return Failure.Unsupported;
                active.Extra = features;
            }
            PublishChange(SnapshotReason.Presentation);
            return Failure.None;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Failure.Disconnected; }
        catch (Exception ex) { return DeviceErrors.From(ex); }
        finally { lock (sync) active.ReadingDetails = false; }
    }

    public void SetGamepadsEnabled(bool enabled)
    {
        lock (sync)
        {
            if (disposed || preferences.GamepadsEnabled == enabled) return;
            preferences = preferences with { GamepadsEnabled = enabled };
            inventoryReady = false;
            GamepadError = Failure.None;
            if (!enabled)
                foreach (var route in routes.Values.Where(r => r.Device.IsSystemGamepad).ToArray())
                {
                    routes.Remove(route.DiscoveryId);
                    route.Present = false;
                    chargeReminders.EndChannel(route.Device.Id);
                    Track(EndSessionAsync(route.Session, route.Device.BusId));
                }
            Save();
        }
        // Native event removal can wait for an in-flight callback. Never hold the monitor lock here.
        if (discovery is IGamepadDiscovery optional) optional.GamepadsEnabled = enabled;
        PublishChange();
    }

    public void SetHistory(bool enabled, int days = BatteryHistory.DefaultDays, bool paused = false)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        lock (sync)
        {
            preferences = preferences with { HistoryEnabled = enabled, HistoryDays = days, HistoryPaused = enabled && paused };
            Save();
        }
        PublishChange();
    }

    public SettingsRestore Preview(SettingsBackup backup)
    {
        lock (sync) return backup.Preview(preferences, Snapshot().Where(c => c.AllowsBinding).Select(c => c.Id));
    }

    public bool Restore(SettingsRestore preview, SettingsWriter writer)
    {
        lock (sync)
        {
            if (disposed || preview.Merge(preferences) is not { } candidate) return false;
            // On any disk error the atomic settings store retains the original.
            // Paused routes, association data and active sessions are unchanged.
            writer.SaveImport(candidate);
            preferences = candidate;
        }
        PublishChange();
        return true;
    }

    public void Snooze(string id, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        lock (sync)
        {
            preferences.SetDevice(id, preferences.For(id) with { SnoozeUntil = time.GetUtcNow() + duration });
            BindingAlerts.ClearGroup(preferences, id);
            foreach (var key in preferences.Alerts.Keys.Where(k => k.StartsWith(id + "/", StringComparison.Ordinal)).ToList())
                preferences.Alerts.Remove(key);
            Save();
        }
        PublishChange();
    }

    // Change the pin and visibility in the same saved snapshot. Undoing a hide
    // must not displace a pin the user selected more recently.
    public bool TrySetHidden(string id, bool hidden, bool restorePin = false)
    {
        lock (sync)
        {
            if (disposed || !routes.Values.Any(r => Group(r) == id)) return false;
            var options = preferences.For(id);
            if (options.Hidden == hidden || !Preferences.HasRoom(preferences.Devices, id)) return false;
            preferences.SetDevice(id, options with { Hidden = hidden });
            if (hidden && preferences.Pinned == id) preferences = preferences with { Pinned = null };
            else if (!hidden && restorePin && preferences.Pinned == null) preferences = preferences with { Pinned = id };
            Save();
        }
        PublishChange(SnapshotReason.Presentation);
        return true;
    }

    public void Pin(string? id)
    {
        lock (sync)
        {
            if (id != null && preferences.For(id).Hidden) return;
            preferences = preferences with { Pinned = id };
            Save();
        }
        PublishChange(SnapshotReason.Presentation);
    }

    public void Merge(string primary, string secondary) => TryMerge(primary, secondary);

    public void Split(string id) => TrySplit(id, null);

    // A confirmation dialog can span a replug, a receiver handover or an
    // automatic binding. Freeze exactly the group that was shown to the user.
    public Preferences? GetHistoryClearSettings(DeviceCard shown)
    {
        lock (sync)
        {
            if (disposed || suspended || Snapshot().FirstOrDefault(c => c.Id == shown.Id) is not { } current ||
                !ConnectionBinding.StillCurrent(shown, current)) return null;
            return preferences.Copy();
        }
    }

    public bool TrySplit(DeviceCard shown) => TrySplit(shown.Id, shown);

    private bool TrySplit(string id, DeviceCard? shown)
    {
        lock (sync)
        {
            var card = Snapshot().FirstOrDefault(x => x.Id == id);
            if (disposed || card is null || !card.CanSplit ||
                shown != null && !ConnectionBinding.StillCurrent(shown, card)) return false;
            // A confirmed group may need new independent settings for the split.
            // Stage it so a full table cannot leave a half-split association.
            var candidate = preferences.Copy();
            DeviceLayout.Split(candidate, card);
            if (candidate.Groups.Count > Preferences.DeviceLimit || candidate.Devices.Count > Preferences.DeviceLimit)
                throw new DeviceCapacityException();
            lastBinding = null;
            foreach (var connection in card.BoundConnections)
                if (candidate.KnownConnections.GetValueOrDefault(connection.Id) is { PairProof: not null } info)
                    candidate.KnownConnections[connection.Id] = info with { PairProof = null };
            preferences = candidate;
            RetireGroup(id, DeviceLayout.GroupOf(card.Device, preferences));
            var separated = card.BoundConnections.Select(c => c.Id).ToArray();
            // Limit work as well as storage, even for a very large imported group.
            int remainingPairs = Preferences.SuggestionLimit;
            for (int i = 0; i < separated.Length && remainingPairs > 0; i++)
                for (int j = i + 1; j < separated.Length && remainingPairs > 0; j++, remainingPairs--)
                    SuppressPair(separated[i], separated[j]);
            BindingAlerts.Separate(preferences, card, id);
            PruneInactiveAlerts(keep: card.BoundConnections.Select(mode => mode.Id));
            var ids = card.Channels.Select(channel => channel.Device.Id).ToHashSet();
            foreach (var route in routes.Values.Where(r => ids.Contains(r.Device.Id)))
                ResetAfterBinding(route);
            Save();
        }
        PublishChange();
        return true;
    }

    // The tray and the alert rule use one snapshot, including the same freshness boundary.
    private readonly ChargeReminders chargeReminders = new();

    public DeviceSnapshot ReviewReminders(INotifications sink)
    {
        lock (sync)
        {
            var snapshot = Capture();
            if (suspended || disposed) return snapshot;
            bool changed = ReviewDischargeQuiet(snapshot);
            if (changed) snapshot = Capture();
            Action<DeviceCard, Cell, AlertSeverity>? accepted =
                lastBinding is { Expires.Due: false } change ? change.RecordAlert : null;
            changed |= Services.ReminderReview.Apply(snapshot, preferences, chargeReminders, sink, accepted, Fault);
            if (!changed) return snapshot;
            PruneInactiveAlerts(snapshot.Cards);
            Save();
            return Capture();
        }
    }

    private void PruneInactiveAlerts(IReadOnlyList<DeviceCard>? cards = null, IEnumerable<string>? keep = null,
        Preferences? candidate = null)
    {
        var alerts = (candidate ?? preferences).Alerts;
        if (alerts.Count <= Preferences.AlertLimit) return;
        var active = (cards ?? Capture().Cards).Where(c => c.Online).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        // A split can turn one latch back into two. The restored member may
        // be temporarily unplugged, so protect it until the next real sample.
        if (keep != null) active.UnionWith(keep);
        foreach (var (key, severity) in alerts)
        {
            int separator = key.IndexOf('/', StringComparison.Ordinal);
            if (severity != AlertSeverity.None && separator > 0 && active.Contains(key[..separator])) continue;
            alerts.Remove(key);
            if (alerts.Count <= Preferences.AlertLimit) return;
        }
    }

    public void Suspend(PauseCause cause = PauseCause.User)
    {
        lock (sync)
        {
            chargeReminders.Reset();
            if (disposed || suspended) return;
            suspended = true;
            ForgetUnitEvidence();
            readingInventoryReady = false;
            inventoryReady = false;
            originalUsb = null;
            generation++;
            var previous = discoveryEpoch;
            discoveryEpoch = new();
            Track(CancelDiscoveryAsync(previous));
            foreach (var route in routes.Values)
            {
                // Watching stops during suspension, so a same-path replacement cannot be ruled out.
                route.StopTrial(cause switch
                {
                    PauseCause.Sleep => PreviewStop.Sleep,
                    PauseCause.ScreenLock => PreviewStop.ScreenLock,
                    _ => PreviewStop.Pause
                });
                Invalidate(route, LinkState.Unknown, Failure.Unavailable);
            }
        }
        PublishChange();
    }

    private static async Task CancelDiscoveryAsync(CancellationTokenSource epoch)
    {
        try { await epoch.CancelAsync().ConfigureAwait(false); }
        finally { epoch.Dispose(); }
    }

    public async Task ResumeAsync()
    {
        lock (sync)
        {
            if (disposed) return;
            suspended = false;
            generation++;
        }
        await RefreshAsync(force: true).ConfigureAwait(false);
    }

    private Task? shutdown;

    public ValueTask DisposeAsync()
    {
        lock (sync)
        {
            if (disposed) return new(shutdown ?? Task.CompletedTask);
            disposed = true;
            originalUsb = null;
            discovery.Removed -= OnRemoved;
            if (discovery is IBluetoothConnectionEvents radio) radio.BluetoothConnected -= OnBluetoothConnected;
            generation++;
            foreach (var route in routes.Values) Track(EndSessionAsync(route.Session, route.Device.BusId));
            return new(shutdown = ShutdownAsync(pending.ToArray()));
        }
    }

    private async Task ShutdownAsync(Task[] work)
    {
        // Bound the caller's wait, never shorten a still-running operation's
        // ownership of its adapter. Native disposal also stays off the UI thread.
        var cleanup = Task.Run(() => DrainAndReleaseAsync(work));
        try
        {
            var result = await cleanup.WaitAsync(TimeSpan.FromSeconds(3), time).ConfigureAwait(false);
            if (result != Failure.None) Fault?.Invoke(result);
        }
        catch (TimeoutException) { Fault?.Invoke(Failure.Timeout); }
    }

    private async Task<Failure> DrainAndReleaseAsync(Task[] work)
    {
        var result = Failure.None;
        try { await Task.WhenAll(work.Append(CancelDiscoveryAsync(discoveryEpoch))).ConfigureAwait(false); }
        catch (Exception) { result = Failure.SystemError; }

        // Discovery and descriptor selection run outside sync. After this
        // barrier all later refreshes see disposed before touching the sources.
        await scanning.WaitAsync().ConfigureAwait(false);
        scanning.Release();
        await runner.WhenIdleAsync().ConfigureAwait(false);
        foreach (var adapter in adapters) await ReleaseAsync(adapter).ConfigureAwait(false);
        await ReleaseAsync(discovery).ConfigureAwait(false);
        return result;
    }
}
