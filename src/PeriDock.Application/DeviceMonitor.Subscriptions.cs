using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private sealed class Registration
    {
        public Queue<Observation>? Early = new();
        public bool RetryOnRequest;
        public PollDelay RetryAfter;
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
                            changed = buffer.Count > 0;
                            foreach (var update in buffer) Accept(route, update);
                            attempt.Early = null;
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

    private void Received(Route route, Session active, Registration attempt, Observation update)
    {
        lock (sync)
        {
            if (active.Registration != attempt || !IsActive(route, active)) return;
            if (attempt.Early is { } buffer)
            {
                // A notification may precede the CCCD acknowledgement. Keep a bounded provisional queue.
                if (buffer.Count == Observation.MaxParts) buffer.Dequeue();
                buffer.Enqueue(update);
                return;
            }
            if (active.Subscription == null) return;
            if (active.Running && update.State == LinkState.Online && update.Error == Failure.None &&
                update.HasValidCells(time.GetUtcNow()))
            {
                var recent = active.NotifiedDuringRead ??= new(StringComparer.Ordinal);
                foreach (var cell in update.Cells)
                    if (recent.Count < Observation.MaxParts) recent.Add(cell.Part);
            }
            Accept(route, update);
        }
        Changed?.Invoke();
    }
}
