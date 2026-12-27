using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    // A USB receiver remains enumerated even when its wireless child disappears.
    // This schedule belongs to one *live* transport session, not to a saved card.
    private sealed class LinkWatch(ReceiverLink link)
    {
        public ReceiverLink Link { get; } = link;
        public PollDelay Next;
        public PollDelay IdleDeadline;
        public int Errors;
        public bool RetryBattery;
    }

    private void UpdateLinkWatch(Route route, Observation report)
    {
        var session = route.Session;
        if (report.RadioLink is not { } link || session.Adapter is not IReceiverLinkReader ||
            route.Device is not { Link: LinkKind.Receiver, Kind: DeviceKind.Mouse, PollSensitive: false,
                PreviewProtocol: false, ListenOnly: false, ReceiverSlots: 0 })
        {
            session.Watch = null;
            return;
        }
        // A just-awakened mouse can initially send an empty battery payload.
        // Allow one early retry. Repeated zeros stay on the normal pending policy.
        bool retry = link.Online && report.Error is Failure.Pending or Failure.Timeout &&
            session.Watch?.RetryBattery != true;
        if (link.Online && report.Error != Failure.None && !retry)
        {
            session.Watch = null;
            return;
        }
        session.Watch = new(link) { RetryBattery = retry };
        ScheduleLink(session.Watch);
    }

    private void ScheduleLink(LinkWatch watch)
    {
        watch.Errors = 0;
        watch.Next = new(time, TimeSpan.FromSeconds(watch.Link.Online && !watch.RetryBattery ? 10 : 2));
        watch.IdleDeadline = new(time, TimeSpan.FromSeconds(20));
    }

    private bool Watchable(Route route)
    {
        if (!route.Present || route.Session.Watch == null || route.Session.Subscription != null ||
            route.Samples.NeedsWakeConfirmation || Paused(route)) return false;
        // A cable or another active bound mode already supplies this device.
        // Its removal triggers the normal immediate recheck of wireless peers.
        var group = Group(route);
        foreach (var other in routes.Values)
            if (other != route && other.Present && (other.Device.IsWired || other.Samples.HasLiveEvidence) &&
                other.Session.Watch == null && Group(other) == group) return false;
        return true;
    }

    public TimeSpan? NextReceiverCheckDelay()
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady) return null;
            TimeSpan? next = null;
            foreach (var route in routes.Values)
            {
                if (!Watchable(route)) continue;
                var delay = route.Session.Watch!.Next.Remaining;
                if (route.ReadCooldown.Remaining > delay) delay = route.ReadCooldown.Remaining;
                if ((route.Session.Running || removedWhileScanning != null) && delay < TimeSpan.FromMilliseconds(250))
                    delay = TimeSpan.FromMilliseconds(250);
                if (next == null || delay < next) next = delay;
            }
            return next;
        }
    }

    public Task CheckReceiverLinksAsync(bool sessionIdle)
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady || removedWhileScanning != null) return Task.CompletedTask;
            List<Task>? checks = null;
            foreach (var route in routes.Values)
            {
                var active = route.Session;
                if (active.Watch is not { } watch || !watch.Next.Due || active.Running ||
                    !route.ReadCooldown.Due || active.Adapter is not IReceiverLinkReader reader || !Watchable(route)) continue;
                // The Windows session's idle flag is only a power-saving hint.
                // Never treat user activity as evidence that *this* mouse is online.
                if (!watch.Link.Online && sessionIdle && !watch.IdleDeadline.Due)
                {
                    watch.Next = new(time, TimeSpan.FromSeconds(2));
                    continue;
                }
                active.Running = true;
                var work = CheckLinkAsync(route, active, watch, reader);
                Track(work);
                (checks ??= []).Add(work);
            }
            return checks == null ? Task.CompletedTask : Task.WhenAll(checks);
        }
    }

    private async Task CheckLinkAsync(Route route, Session active, LinkWatch watch, IReceiverLinkReader reader)
    {
        var endpoint = route.Device;
        var token = active.Stop.Token;
        bool changed = false;
        try
        {
            var update = await runner.RunAsync(endpoint.BusId, ct =>
            {
                CheckAdmission(route, active, token);
                return reader.ReadLinkChangeAsync(endpoint, watch.RetryBattery ? null : watch.Link, ct);
            }, token).ConfigureAwait(false);
            lock (sync)
            {
                if (!IsActive(route, active) || watch != active.Watch || !Watchable(route)) return;
                if (update == null) ScheduleLink(watch);
                else
                {
                    Accept(route, update);
                    changed = true;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            lock (sync)
            {
                if (!IsActive(route, active) || watch != active.Watch) return;
                // Busy, timeout and malformed packets do not say the child went to sleep.
                // Leave battery freshness and its independent polling deadline intact.
                watch.Next = new(time, TimeSpan.FromSeconds(30 << Math.Min(watch.Errors, 2)));
                watch.Errors = Math.Min(3, watch.Errors + 1);
            }
            Fault?.Invoke(DeviceErrors.From(ex));
        }
        finally { lock (sync) active.Running = false; }
        if (changed) Changed?.Invoke();
    }
}
