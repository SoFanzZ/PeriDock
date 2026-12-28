using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private sealed class DriverLease(Func<bool> check, Action restore) : IDriverLease
    {
        public bool StillHeld => check();
        public void Restore() => restore();
    }

    public string? TryRestoreForDriver(DeviceCard shown, string? channelId)
    {
        string bus;
        lock (sync)
        {
            if (disposed || CurrentDriverCard(shown) is not { } current) return null;
            var choices = current.Channels.Where(c => c.BusReleased &&
                (channelId == null || c.Device.Id == channelId)).DistinctBy(c => c.Device.BusId).Take(2).ToArray();
            if (choices is not [var selected]) return null;
            bus = selected.Device.BusId;
            if (!RestoreLocked(bus, selected.Handoff)) return null;
        }
        PublishChange();
        return bus;
    }

    private DeviceCard? CurrentDriverCard(DeviceCard shown)
    {
        var current = Capture().Cards.FirstOrDefault(c => c.Id == shown.Id);
        return current != null && DriverHandoff.SameCommand(shown, current) ? current : null;
    }

    public async Task<IDriverLease?> TryHandoffAsync(DeviceCard shown, ChannelView target)
    {
        string busId = target.Device.BusId;
        Task[] closing;
        (Route Route, Session Session)[] selected;
        long token;
        lock (sync)
        {
            if (disposed || releasedBuses.ContainsKey(busId) ||
                !routes.Values.Any(r => r.Present && r.Device.BusId == busId)) return null;
            if (CurrentDriverCard(shown) is not { } current ||
                !DriverHandoff.Targets(current).Any(c => c.SameConnection(target) &&
                    DriverHandoff.Stamp(c) == DriverHandoff.Stamp(target) && c.Device.SameHardware(target.Device)))
                return null;
            token = ++nextHandoff;
            releasedBuses.Add(busId, token);
            closing = routes.Values.Where(r => r.Device.BusId == busId)
                .Select(r => Invalidate(r, LinkState.Unknown, Failure.Unavailable)).ToArray();
            selected = routes.Values.Where(r => r.Present && r.Device.BusId == busId)
                .Select(r => (r, r.Session)).ToArray();
        }

        // The release itself replaces sessions. Validate against the post-release
        // sessions and this lease, including when the dispatcher resumes later.
        bool Held()
        {
            lock (sync)
            {
                if (disposed || releasedBuses.GetValueOrDefault(busId) != token ||
                    !selected.All(item => item.Route.Present && item.Route.Session == item.Session)) return false;
                var current = Capture().Cards.FirstOrDefault(c => c.Id == shown.Id);
                return current != null && current.Options.DriverUrl == shown.Options.DriverUrl &&
                    current.Channels.Any(c => c.Handoff == token && DriverHandoff.StillHeld(c, target.Device));
            }
        }

        bool transferred = false;
        try
        {
            PublishChange();
            using var wait = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await Task.WhenAll(closing).WaitAsync(wait.Token).ConfigureAwait(false);
            await runner.RunAsync(busId, _ => Task.FromResult(true), wait.Token).ConfigureAwait(false);
            if (!Held()) return null;
            transferred = true;
            return new DriverLease(Held, () => RestoreBus(busId, token));
        }
        catch (Exception) { return null; }
        finally
        {
            if (!transferred) RestoreBus(busId, token);
        }
    }

    private bool RestoreLocked(string busId, long token)
    {
        if (disposed || token == 0 || releasedBuses.GetValueOrDefault(busId) != token) return false;
        releasedBuses.Remove(busId);
        foreach (var route in routes.Values.Where(r => r.Device.BusId == busId)) route.Poll = default;
        return true;
    }

    private void RestoreBus(string busId, long token)
    {
        lock (sync)
        {
            if (!RestoreLocked(busId, token)) return;
        }
        PublishChange();
    }
}
