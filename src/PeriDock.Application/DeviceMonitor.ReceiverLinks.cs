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
        public bool RetryBattery;
        public ReceiverWakeTarget? Observation;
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
        // At most one idle link check per regular battery interval. Leave
        // room for a two-minute sleep timer before consulting the receiver.
        session.Watch = new(link)
        {
            RetryBattery = retry,
            Next = link.Online ? new(time, TimeSpan.FromSeconds(retry ? 2 : 125)) : PollDelay.Disabled
        };
    }

    private bool Watchable(Route route)
    {
        return route.Present && route.Session.Watch is { Link.Online: true } && route.Session.Subscription == null &&
            !route.Samples.NeedsWakeConfirmation && !Paused(route) && !OtherModeActive(route);
    }

    private bool OtherModeActive(Route route)
    {
        // The cable wins even without a battery field. Input-only wakeups
        // can identify the new pointer directly. For other wakeups a wireless
        // peer protects the group only while its evidence is still current.
        var group = Group(route);
        foreach (var other in routes.Values)
        {
            if (other == route || !other.Present ||
                !other.Device.IsWired && (route.ActivityOnly || !other.Samples.HasLiveEvidence)) continue;
            if (Group(other) == group &&
                (other.Device.IsWired || other.Samples.HasFreshEvidence(other.Device, time.GetUtcNow()))) return true;
        }
        return false;
    }

    public TimeSpan? NextReceiverCheckDelay()
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady) return null;
            TimeSpan? next = null;
            foreach (var route in routes.Values)
            {
                var active = route.Session;
                if (active.BluetoothReview.Scheduled)
                {
                    var remaining = active.BluetoothReview.Remaining;
                    if ((active.Running || removedWhileScanning != null) && remaining < TimeSpan.FromMilliseconds(250))
                        remaining = TimeSpan.FromMilliseconds(250);
                    if (next == null || remaining < next) next = remaining;
                    continue;
                }
                bool waking = active.WakeTarget != null || active.SlotWakePending;
                // Re-arm raw input once at the end of the quiet period. No USB
                // scan, request, or recurring timer is needed while idle.
                if (!waking && route.ActivityOnly && route.Present && active.Adapter != null && !Paused(route))
                {
                    var rearm = route.Poll.Remaining;
                    if (route.ReadCooldown.Remaining > rearm) rearm = route.ReadCooldown.Remaining;
                    if (rearm > TimeSpan.Zero && rearm < TimeSpan.MaxValue && (next == null || rearm < next))
                        next = rearm;
                    continue;
                }
                if (!waking && !Watchable(route)) continue;
                var delay = waking ? active.WakeDelay.Remaining : active.Watch!.Next.Remaining;
                // A verified input may bypass timeout backoff once. Keep the
                // original deadline intact until the hint has been rechecked.
                bool timeoutHint = active.WakeTarget != null && route.SessionDelay && route.Samples.Error == Failure.Timeout;
                if (!timeoutHint && route.ReadCooldown.Remaining > delay) delay = route.ReadCooldown.Remaining;
                if ((route.Session.Running || removedWhileScanning != null) && delay < TimeSpan.FromMilliseconds(250))
                    delay = TimeSpan.FromMilliseconds(250);
                if (next == null || delay < next) next = delay;
            }
            return next;
        }
    }

    public Task CheckReceiverLinksAsync(bool sessionIdle) => CheckReceiverLinksAsync(sessionIdle, null);

    // Null means the caller cannot establish per-pointer inactivity. An
    // empty collection opts into a bounded observation, never into a read.
    public Task CheckReceiverLinksAsync(bool sessionIdle, IReadOnlyCollection<ReceiverWakeTarget>? quietPointers)
    {
        lock (sync)
        {
            if (disposed || suspended || !inventoryReady || removedWhileScanning != null) return Task.CompletedTask;
            List<Task>? checks = null;
            Dictionary<string, Task>? slotBatches = null;
            foreach (var route in routes.Values)
            {
                var active = route.Session;
                if (active.SlotWakePending)
                {
                    if (active.Running || !active.WakeDelay.Due || !route.ReadCooldown.Due) continue;
                    active.SlotWakePending = false;
                    if (!CanWakeSlot(route, active) || active.Adapter is not { } selected) continue;
                    active.SlotWakeCooldown = new(time, TimeSpan.FromSeconds(30));
                    var bus = route.Device.BusId;
                    var workForSlot = StartRead(route, selected, fresh: true, prior: slotBatches?.GetValueOrDefault(bus),
                        onActivity: true);
                    (slotBatches ??= [])[bus] = workForSlot;
                    (checks ??= []).Add(workForSlot);
                    continue;
                }
                if (active.WakeTarget is { } target)
                {
                    if (!active.WakeDelay.Due || active.Running) continue;
                    active.WakeTarget = null;
                    if (!active.WakeExpiry.Due &&
                        ActivityTarget(route) == target && active.Adapter is { } adapter)
                    {
                        if (route.SessionDelay && route.Samples.Error == Failure.Timeout) route.ReadCooldown = default;
                        (checks ??= []).Add(StartRead(route, adapter, fresh: true, prior: null, onActivity: true));
                    }
                    continue;
                }
                if (active.Watch is not { } watch || !watch.Next.Due || active.Running ||
                    !route.ReadCooldown.Due || active.Adapter is not IReceiverLinkReader reader || !Watchable(route)) continue;
                // Only the verified ATK receiver has an independent idle-link
                // check. Ordinary activity never causes cross-device reads.
                if (!watch.RetryBattery && !route.Poll.Due && !sessionIdle && !mouseUnavailable &&
                    quietPointers != null && watch.Observation == null && ObservationTarget(route) is { } pointer)
                {
                    // A busy keyboard must not mask a sleeping mouse. Spend
                    // the existing check only after a brief, source-specific
                    // observation, once per normal interval and never by polling.
                    watch.Observation = pointer;
                    watch.Next = new(time, TimeSpan.FromSeconds(3));
                    continue;
                }
                if (!watch.RetryBattery && (route.Poll.Due || !sessionIdle &&
                    (mouseUnavailable || watch.Observation is not { } observed ||
                        quietPointers?.Contains(observed) != true || ObservationTarget(route) != observed)))
                {
                    active.Watch = null;
                    continue;
                }
                active.Running = true;
                var work = CheckLinkAsync(route, active, watch, reader);
                Track(work);
                (checks ??= []).Add(work);
            }
            if (ReviewBluetoothProperties() is { } review)
            {
                Track(review);
                (checks ??= []).Add(review);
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
                if (update == null) active.Watch = null;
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
                active.Watch = null;
            }
            Fault?.Invoke(DeviceErrors.From(ex));
        }
        finally { lock (sync) active.Running = false; }
        if (changed) PublishChange();
    }
}
