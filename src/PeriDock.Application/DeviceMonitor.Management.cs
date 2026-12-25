using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // A user opening the panel may have just woken a sleeping mouse. Keep normal idle backoff,
    // and only expedite a visible, still-present receiver whose child actually reported offline.
    public bool RequestVisibleLinkChecks()
    {
        lock (sync)
        {
            if (suspended || disposed) return false;
            var snapshot = Capture();
            bool requested = false;
            foreach (var card in snapshot.Cards)
            {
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
        lock (sync)
        {
            bool toggle = preferences.For(id).Paused != value.Paused;
            preferences.Devices[id] = value;
            if (toggle)
                foreach (var route in routes.Values.Where(r => Group(r) == id))
                    Invalidate(route, LinkState.Unknown, Failure.Unavailable);
            Save();
        }
        Changed?.Invoke();
    }

    // Hand a shared receiver to its vendor application only after its in-flight I/O is drained.
    public async Task<bool> ReleaseBusAsync(string busId)
    {
        Task[] closing;
        lock (sync)
        {
            if (disposed) return false;
            releasedBuses.Add(busId);
            closing = routes.Values.Where(r => r.Device.BusId == busId)
                .Select(r => Invalidate(r, LinkState.Unknown, Failure.Unavailable)).ToArray();
        }
        Changed?.Invoke();
        try
        {
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Task.WhenAll(closing).WaitAsync(wait.Token).ConfigureAwait(false);
            await runner.RunAsync(busId, _ => Task.FromResult(true), wait.Token).ConfigureAwait(false);
            lock (sync) return !disposed && releasedBuses.Contains(busId);
        }
        catch (Exception) { return false; }
    }

    public void RestoreBus(string busId)
    {
        lock (sync)
        {
            if (!releasedBuses.Remove(busId)) return;
            foreach (var route in routes.Values.Where(r => r.Device.BusId == busId)) route.Poll = default;
        }
        Changed?.Invoke();
    }

    // Approval is scoped to one connected channel, not the merged card or other devices of that model.
    public void SetPreview(string deviceId, bool enabled)
    {
        lock (sync)
        {
            var route = routes.Values.FirstOrDefault(r => r.Present && r.Device.Id == deviceId);
            if (disposed || route?.Device.PreviewProtocol != true || route.PreviewEnabled == enabled ||
                (enabled && (suspended || Paused(route)))) return;
            route.PreviewEnabled = enabled;
            Invalidate(route, LinkState.Unknown, enabled ? Failure.Unavailable : Failure.PreviewDisabled);
        }
        Changed?.Invoke();
    }

    // A failed HID watcher leaves a gap in which a same-path replacement cannot be ruled out.
    public void RevokePreviews()
    {
        bool changed = false;
        lock (sync)
        {
            if (disposed) return;
            foreach (var route in routes.Values)
            {
                if (!route.PreviewEnabled) continue;
                route.PreviewEnabled = false;
                Invalidate(route, LinkState.Unknown, Failure.PreviewDisabled);
                changed = true;
            }
        }
        if (changed) Changed?.Invoke();
    }

    // Extra details are strictly on demand. An unsupported optional field cannot replace valid battery telemetry.
    public Task<Failure> ReadFeaturesAsync(string channelId)
    {
        lock (sync)
        {
            var route = routes.Values.FirstOrDefault(r => r.Device.Id == channelId);
            if (route == null || !IsActive(route, route.Session) ||
                route.Samples.View(route.Device, false, time.GetUtcNow()).State != LinkState.Online)
                return Task.FromResult(Failure.Disconnected);
            var active = route.Session;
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
            Changed?.Invoke();
            return Failure.None;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return Failure.Disconnected; }
        catch (Exception ex) { return DeviceErrors.From(ex); }
        finally { lock (sync) active.ReadingDetails = false; }
    }

    public void SetHistory(bool enabled, int days = BatteryHistory.DefaultDays, bool paused = false)
    {
        if (!BatteryHistory.SupportsRetention(days)) throw new ArgumentOutOfRangeException(nameof(days));
        lock (sync)
        {
            preferences = preferences with { HistoryEnabled = enabled, HistoryDays = days, HistoryPaused = enabled && paused };
            Save();
        }
        Changed?.Invoke();
    }

    public void SetUpdateSource(bool preferGitee)
    {
        lock (sync)
        {
            if (preferences.PreferGitee == preferGitee) return;
            preferences = preferences with { PreferGitee = preferGitee };
            Save();
        }
    }

    public void SetUpdateChecks(bool enabled)
    {
        lock (sync)
        {
            if (preferences.CheckUpdatesOnStartup == enabled) return;
            preferences = preferences with { CheckUpdatesOnStartup = enabled };
            Save();
        }
    }

    public SettingsRestore Preview(SettingsBackup backup)
    {
        lock (sync) return backup.Preview(preferences, routes.Values.Select(Group));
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
        Changed?.Invoke();
        return true;
    }

    public void SetTheme(ColorTheme theme)
    {
        if (!Enum.IsDefined(theme)) throw new ArgumentOutOfRangeException(nameof(theme));
        lock (sync)
        {
            if (preferences.Theme == theme) return;
            preferences = preferences with { Theme = theme };
            Save();
        }
    }

    public void SetTaskbarTransparency(bool enabled)
    {
        lock (sync)
        {
            if (preferences.TransparentTaskbar == enabled) return;
            preferences = preferences with { TransparentTaskbar = enabled };
            Save();
        }
    }

    public void SetOrder(ListOrder order)
    {
        lock (sync)
        {
            preferences = preferences with { Sort = order };
            Save();
        }
        Changed?.Invoke();
    }

    public void Snooze(string id, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        lock (sync)
        {
            preferences.Devices[id] = preferences.For(id) with { SnoozeUntil = time.GetUtcNow() + duration };
            foreach (var key in preferences.Alerts.Keys.Where(k => k.StartsWith(id + "/", StringComparison.Ordinal)).ToList())
                preferences.Alerts.Remove(key);
            Save();
        }
        Changed?.Invoke();
    }

    public void Pin(string? id)
    {
        lock (sync)
        {
            preferences = preferences with { Pinned = id };
            Save();
        }
        Changed?.Invoke();
    }

    public void Merge(string primary, string secondary)
    {
        lock (sync)
        {
            if (primary == secondary) return;
            var cards = Snapshot();
            var keep = cards.FirstOrDefault(x => x.Id == primary);
            var move = cards.FirstOrDefault(x => x.Id == secondary);
            if (keep is null || move is null) return;
            DeviceLayout.Merge(preferences, keep, move);
            if (preferences.Pinned == secondary) preferences = preferences with { Pinned = primary };
            foreach (var route in routes.Values.Where(r => Group(r) == primary))
                Invalidate(route, LinkState.Unknown, Failure.Unavailable);
            Save();
        }
        Changed?.Invoke();
    }

    public void Split(string id)
    {
        lock (sync)
        {
            var card = Snapshot().FirstOrDefault(x => x.Id == id);
            if (card is null || !card.CanSplit) return;
            DeviceLayout.Split(preferences, card);
            var ids = card.Channels.Select(channel => channel.Device.Id).ToHashSet();
            foreach (var route in routes.Values.Where(r => ids.Contains(r.Device.Id)))
                Invalidate(route, LinkState.Unknown, Failure.Unavailable);
            Save();
        }
        Changed?.Invoke();
    }

    // The tray and the alert rule use one snapshot, including the same freshness boundary.
    private readonly ChargeReminders chargeReminders = new();

    public DeviceSnapshot ReviewReminders(INotifications sink)
    {
        lock (sync)
        {
            var snapshot = Capture();
            if (suspended || disposed) return snapshot;
            bool changed = false;
            void Review(DeviceCard card, bool criticalOnly)
            {
                try { changed |= Alerts.Review(card, preferences, sink, snapshot.CapturedAt, criticalOnly); }
                catch (Exception ex) { Fault?.Invoke(DeviceErrors.From(ex)); }
            }
            // The shell can replace the previous balloon. Deliver urgent parts before any ordinary
            // parts, independent of custom display order, including on multi-battery devices.
            foreach (var card in snapshot.Cards)
                if (card.IsCritical) Review(card, true);
            foreach (var card in snapshot.Cards) Review(card, false);
            try { chargeReminders.Review(snapshot.Cards, snapshot.CapturedAt, sink); }
            catch (Exception ex) { Fault?.Invoke(DeviceErrors.From(ex)); }
            if (!changed) return snapshot;
            Save();
            return Capture();
        }
    }

    public void Suspend()
    {
        lock (sync)
        {
            chargeReminders.Reset();
            if (disposed || suspended) return;
            suspended = true;
            generation++;
            var previous = discoveryEpoch;
            discoveryEpoch = new();
            Track(CancelDiscoveryAsync(previous));
            foreach (var route in routes.Values)
            {
                // Watching stops during suspension, so a same-path replacement cannot be ruled out.
                route.PreviewEnabled = false;
                Invalidate(route, LinkState.Unknown, Failure.Unavailable);
            }
        }
        Changed?.Invoke();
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

    public async ValueTask DisposeAsync()
    {
        Task[] work;
        lock (sync)
        {
            if (disposed) return;
            disposed = true;
            discovery.Removed -= OnRemoved;
            generation++;
            foreach (var route in routes.Values) Track(EndSessionAsync(route.Session, route.Device.BusId));
            work = pending.ToArray();
        }
        await CancelDiscoveryAsync(discoveryEpoch).ConfigureAwait(false);
        try { await Task.WhenAll(work).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (Exception) { Fault?.Invoke(Failure.Timeout); }
        foreach (var adapter in adapters) await ReleaseAsync(adapter).ConfigureAwait(false);
        await ReleaseAsync(discovery).ConfigureAwait(false);
    }
}
