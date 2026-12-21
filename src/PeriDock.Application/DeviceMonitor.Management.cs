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

    public void SetOrder(ListOrder order)
    {
        lock (sync)
        {
            preferences = preferences with { Sort = order };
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
            foreach (var channel in card.Channels)
                Invalidate(routes[channel.Device.Id], LinkState.Unknown, Failure.Unavailable);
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
