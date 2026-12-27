using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private sealed class Registration
    {
        public Queue<Observation>? Early = new();
        public bool RetryOnRequest;
        public PollDelay RetryAfter;
        private DateTimeOffset? lastPassiveBreak;

        // Silence and radio loss invalidate the previous reading without ending
        // the stream. A queued sample from before that break cannot wake it.
        public bool PredatesPassiveBreak(Observation update, DateTimeOffset now)
        {
            if (update.State != LinkState.Online || update.Error != Failure.None)
            {
                lastPassiveBreak = now;
                return false;
            }
            if (lastPassiveBreak > now) lastPassiveBreak = null; // system clock moved backwards
            return lastPassiveBreak is { } at && update.Cells is [{ Source: Origin.PassiveHid } cell]
                && (cell.SampledAt ?? cell.ReadAt) < at;
        }
    }

    private async Task SubscribeAsync(Route route, Session active, Endpoint endpoint,
        IDeviceAdapter adapter, CancellationToken token)
    {
        Registration attempt;
        lock (sync)
        {
            if (!IsActive(route, active) || active.Registration != null) return;
            active.Registration = attempt = new();
        }
        try
        {
            await runner.RunAsync(endpoint.BusId, async ct =>
            {
                CheckAdmission(route, active, token);
                var lease = await adapter.SubscribeAsync(endpoint,
                    update => Received(route, active, attempt, update), ct).ConfigureAwait(false);
                if (endpoint.ListenOnly && lease == null) throw new DeviceException(Failure.Unsupported);
                if (lease == null) return false;
                bool accepted;
                bool changed = false;
                lock (sync)
                {
                    accepted = !ct.IsCancellationRequested && IsActive(route, active) && active.Registration == attempt;
                    if (accepted)
                    {
                        active.Subscription = lease;
                        SetDue(route, Failure.None);
                        active.SnapshotDeadline = route.Poll;
                        if (attempt.Early is { } buffer)
                        {
                            foreach (var update in buffer)
                            {
                                if (!IsActive(route, active)) break;
                                if (route.Samples.SupersededNotification(update, time.GetUtcNow())) continue;
                                Accept(route, update);
                                changed = true;
                            }
                            attempt.Early = null;
                        }
                        if (lease is IStatusSubscription stream && IsActive(route, active))
                        {
                            if (!changed) route.Samples.Invalidate(LinkState.Unknown, Failure.Pending);
                            changed = true;
                            Track(WatchStreamAsync(route, active, stream));
                        }
                    }
                }
                // A failed setup must be undone before handing the bus to another connection.
                if (!accepted) await ReleaseAsync(lease).ConfigureAwait(false);
                if (changed) Changed?.Invoke();
                return accepted;
            }, token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            lock (sync)
            {
                var reason = DeviceErrors.From(ex);
                if (endpoint.ListenOnly && active.Registration == attempt) active.Registration = null;
                attempt.RetryOnRequest = reason != Failure.Unsupported;
                // Two bounded retries on an already scheduled read. No extra wake-up or
                // automatic retry for unsupported capabilities / denied permissions.
                if (active.RetryCount < 2 && reason is Failure.Timeout or Failure.Unavailable or Failure.Busy)
                {
                    active.RetryCount++;
                    attempt.RetryAfter = new(time, TimeSpan.FromMinutes(12 * active.RetryCount));
                }
            }
            throw;
        }
        finally { lock (sync) attempt.Early = null; }
    }

    private async Task WatchStreamAsync(Route route, Session active, IStatusSubscription stream)
    {
        Failure failure;
        try { failure = await stream.Completion.ConfigureAwait(false); }
        catch (Exception error) { failure = DeviceErrors.From(error); }
        lock (sync)
        {
            if (!IsActive(route, active) || active.Subscription != stream) return;
            active.Subscription = null;
            active.Registration = null;
            if (failure == Failure.None) failure = Failure.Unavailable;
            if (failure is Failure.Disconnected or Failure.PreviewDisabled or Failure.InvalidReport)
                route.StopTrial(failure switch
                {
                    Failure.InvalidReport => PreviewStop.InvalidReport,
                    Failure.Disconnected => PreviewStop.Connection,
                    _ => PreviewStop.Watcher
                });
            Accept(route, Observation.Fault(failure,
                failure == Failure.Disconnected ? LinkState.Offline : LinkState.Unknown));
            if (failure == Failure.Disconnected && route.Mode is ReadingMode.Automatic or ReadingMode.Remembered)
                route.ReadCooldown = route.Poll;
            Track(CloseSubscriptionAsync(route.Device.BusId, stream));
        }
        Changed?.Invoke();
    }

    // A pipe can terminate before Windows reports a USB removal. Preserve the
    // backoff for repeated scans of a broken pipe, but let the new listener
    // attach immediately after an actual removal and fresh authorization.
    private static void RetireBrokenPipeDelay(Route route, Failure removalError)
    {
        if (removalError == Failure.None && route.Device is { ListenOnly: true, PollSensitive: false } &&
            route.Session.Subscription == null && route.Samples.Error == Failure.Disconnected &&
            route.Mode is ReadingMode.Automatic or ReadingMode.Remembered)
            route.ReadCooldown = default;
    }

    private void Received(Route route, Session active, Registration attempt, Observation update)
    {
        lock (sync)
        {
            if (active.Registration != attempt || !IsActive(route, active)) return;
            var now = time.GetUtcNow();
            if (route.Device.ListenOnly && attempt.PredatesPassiveBreak(update, now)) return;
            if (attempt.Early is { } buffer)
            {
                // A notification may precede the CCCD acknowledgement. Keep a bounded provisional queue.
                if (buffer.Count == Observation.MaxParts) buffer.Dequeue();
                buffer.Enqueue(update);
                return;
            }
            // Delivery order need not match the sensor timestamp. An event
            // sampled before the poll cannot reserve that part over a fresh read.
            if (active.Subscription == null || route.Samples.SupersededNotification(update, now)) return;
            if (active.AwaitingBatteryRead && update.State == LinkState.Online && update.Error == Failure.None &&
                update.IsValidUpdate(now))
            {
                if (active.ReadStarted <= now && update is { Absent.Count: 0,
                    Cells: [{ Source: Origin.Gatt, SampledAt: { } sampled }] } && sampled < active.ReadStarted)
                    return;
                // Resolve the race under the same lock as the read. Do not publish
                // a provisional low alert before a pending disconnect arrives.
                var pending = active.PendingNotifications ??= new();
                if (pending.Count == Observation.MaxParts * 2) pending.Dequeue();
                pending.Enqueue(update);
                return;
            }
            Accept(route, update);
        }
        Changed?.Invoke();
    }

    private Dictionary<string, DateTimeOffset>? FinishNotifications(Route route, Session active, bool disconnected,
        out Queue<Observation>? power, Observation? completed = null)
    {
        power = null;
        active.AwaitingBatteryRead = false;
        var pending = active.PendingNotifications;
        active.PendingNotifications = null;
        if (pending == null || disconnected) return null;
        Dictionary<string, DateTimeOffset>? recent = null;
        var now = time.GetUtcNow();
        foreach (var update in pending)
        {
            if (!update.IsValidUpdate(now) || route.Samples.SupersededNotification(update, now)) continue;
            if (update.Status is { } status)
            {
                // An already-live component may have briefly charged before the
                // next gauge sample. Its transition can end discharge quiet, but
                // must never replace that newer reading's actual power state.
                if (status.ObservedAt >= active.ReadStarted &&
                    ConfirmedAcrossPoll(status, completed, pending, now))
                    Accept(route, update);
                // Returning components still need the new gauge first. ApplyStatus
                // rejects older events once the final level has been accepted.
                power = pending;
                continue;
            }
            recent ??= new(StringComparer.Ordinal);
            foreach (var cell in update.Cells)
                if (recent.Count < Observation.MaxParts || recent.ContainsKey(cell.Part))
                    recent[cell.Part] = cell.SampledAt ?? cell.ReadAt;
            // Honor an earlier removal immediately in case the poll fails or
            // yields only a Windows aggregate. Let a newer direct read replace it.
            foreach (var removed in update.Absent)
                if ((recent.Count < Observation.MaxParts || recent.ContainsKey(removed.Part)) &&
                    (active.ReadStarted > now || removed.ObservedAt >= active.ReadStarted))
                    recent[removed.Part] = removed.ObservedAt;
            Accept(route, update);
        }
        return recent;
    }

    private static bool ConfirmedAcrossPoll(BatteryStatusUpdate status, Observation? completed,
        Queue<Observation> pending, DateTimeOffset now)
    {
        if (completed is not { State: LinkState.Online, Error: Failure.None } || !completed.IsValidUpdate(now) ||
            pending.Any(p => p.Absent.Any(a => a.Part == status.Part))) return false;
        var sample = completed.Cells.FirstOrDefault(c => c.Source == Origin.Gatt && c.Part == status.Part);
        return sample != null && (sample.SampledAt > status.ObservedAt ||
            pending.Any(p => p.Cells.Any(c => c.Part == status.Part && c.Source == Origin.Gatt &&
                c.SampledAt > status.ObservedAt && c.ReadAt <= now)));
    }

    private void FinishPower(Route route, Session active, Queue<Observation>? pending)
    {
        if (pending == null || !IsActive(route, active)) return;
        foreach (var update in pending)
            if (update.Status != null) Accept(route, update);
    }
}
