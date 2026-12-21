using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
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
            foreach (var route in routes.Values.Where(r => r.Device.BusId == busId)) route.Due = default;
        }
        Changed?.Invoke();
    }

    // Approval is scoped to one connected channel, not the merged card or other devices of that model.
    public void SetPreview(string deviceId, bool enabled)
    {
        lock (sync)
        {
            var route = routes.Values.FirstOrDefault(r => r.Present && r.Device.Id == deviceId);
            if (disposed || route?.Device.PreviewProtocol != true || route.PreviewEnabled == enabled) return;
            route.PreviewEnabled = enabled;
            Invalidate(route, LinkState.Unknown, enabled ? Failure.Unavailable : Failure.PreviewDisabled);
        }
        Changed?.Invoke();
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
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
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
            if (card is null || card.Channels.Count < 2) return;
            DeviceLayout.Split(preferences, card);
            var ids = card.Channels.Select(channel => channel.Device.Id).ToHashSet();
            foreach (var route in routes.Values.Where(r => ids.Contains(r.Device.Id)))
                Invalidate(route, LinkState.Unknown, Failure.Unavailable);
            Save();
        }
        Changed?.Invoke();
    }

    public void ReviewReminders(INotifications sink)
    {
        lock (sync)
        {
            if (suspended || disposed) return;
            var now = time.GetUtcNow();
            bool changed = false;
            foreach (var card in Snapshot()) changed |= Alerts.Review(card, preferences, sink, now);
            if (changed) Save();
        }
    }

    public void Suspend()
    {
        lock (sync)
        {
            if (disposed || suspended) return;
            suspended = true;
            generation++;
            foreach (var route in routes.Values) Invalidate(route, LinkState.Unknown, Failure.Unavailable);
        }
        Changed?.Invoke();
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
            generation++;
            foreach (var route in routes.Values) Track(EndSessionAsync(route.Session));
            work = pending.ToArray();
        }
        await lifetime.CancelAsync().ConfigureAwait(false);
        try { await Task.WhenAll(work).WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
        catch (Exception) { Fault?.Invoke(Failure.Timeout); }
        foreach (var adapter in adapters) await ReleaseAsync(adapter).ConfigureAwait(false);
        await ReleaseAsync(discovery).ConfigureAwait(false);
        lifetime.Dispose();
    }
}
