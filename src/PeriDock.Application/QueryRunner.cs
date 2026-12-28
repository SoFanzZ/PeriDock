using PeriDock.Core;

namespace PeriDock.Application;

/// <summary>Serialize the real work, including late operations whose caller has already timed out.</summary>
public sealed class QueryRunner(TimeSpan timeout, TimeProvider? time = null)
{
    private sealed class Lane : IDisposable
    {
        public readonly SemaphoreSlim Signal = new(1, 1);
        public int Users;
        public void Dispose() => Signal.Dispose();
    }

    private readonly object sync = new();
    private readonly Dictionary<string, Lane> gates = [];
    internal const int MaxConcurrentReads = 8;
    private SemaphoreSlim? capacity;
    private TaskCompletionSource? idle;
    public int ActiveBuses { get { lock (sync) return gates.Count; } }

    // Called after the monitor has stopped admitting work. A timed-out caller
    // can be gone while its native query still owns the adapter and bus.
    internal Task WhenIdleAsync()
    {
        lock (sync)
            return gates.Count == 0 ? Task.CompletedTask :
                (idle ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }

    public async Task<T> RunAsync<T>(string bus, Func<CancellationToken, Task<T>> work, CancellationToken session)
    {
        using var deadline = new CancellationTokenSource(timeout, time ?? TimeProvider.System);
        // Dispose the link before the deadline. Adapter callbacks run separately on their own token.
        using var link = session.UnsafeRegister(static state => ((CancellationTokenSource)state!).Cancel(), deadline);
        var token = deadline.Token;
        var delivery = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var actual = DeliverAsync(bus, work, delivery, session, token);
        try
        {
            var value = await delivery.Task.ConfigureAwait(false);
            await actual.ConfigureAwait(false);
            return value;
        }
        catch (OperationCanceledException) when (!session.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Timeout);
        }
    }

    private async Task DeliverAsync<T>(string bus, Func<CancellationToken, Task<T>> work,
        TaskCompletionSource<T> delivery, CancellationToken session, CancellationToken token)
    {
        try
        {
            await SerializeAsync(bus, async () =>
            {
                // Only a running operation can outlive its caller. Queued cancellations
                // propagate through SerializeAsync's finally before delivery is completed,
                // so a cancelled waiter cannot still be counted after the next handoff.
                using var cutoff = token.Register(() => delivery.TrySetCanceled(token));
                // CancelAsync marks the parent immediately. Its linked deadline callback can run later.
                session.ThrowIfCancellationRequested();
                token.ThrowIfCancellationRequested();
                // A native callback may block in CancelIoEx or throw. Never register it on the token
                // that delivers the caller's deadline. Keep the bus until the callback also drains.
                using var io = new CancellationTokenSource();
                Task draining = Task.CompletedTask;
                try
                {
                    T value;
                    using (token.Register(() => draining = io.CancelAsync()))
                    {
                        io.Token.ThrowIfCancellationRequested();
                        value = await work(io.Token).ConfigureAwait(false);
                    }
                    // Disconnect the relay before handing ownership to the caller. A later deadline
                    // cannot cancel a successfully returned subscription.
                    if (session.IsCancellationRequested) delivery.TrySetCanceled(session);
                    if (token.IsCancellationRequested) delivery.TrySetCanceled(token);
                    if (!delivery.TrySetResult(value) && value is IAsyncDisposable resource)
                        await resource.DisposeAsync().ConfigureAwait(false);
                }
                finally { await draining.ConfigureAwait(false); }
            }, token, limitReads: true).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            if (session.IsCancellationRequested) delivery.TrySetCanceled(session);
            else if (token.IsCancellationRequested) delivery.TrySetCanceled(token);
            else delivery.TrySetException(ex);
        }
    }

    internal async Task SerializeAsync(string bus, Func<Task> work, CancellationToken token, bool limitReads = false)
    {
        Lane lane;
        SemaphoreSlim? pool;
        lock (sync)
        {
            if (!gates.TryGetValue(bus, out lane!)) gates.Add(bus, lane = new());
            lane.Users++;
            pool = limitReads ? capacity ??= new(MaxConcurrentReads, MaxConcurrentReads) : null;
        }
        bool entered = false, acquired = false;
        try
        {
            await lane.Signal.WaitAsync(token).ConfigureAwait(false);
            entered = true;
            // Wait for our own bus first. A queue behind one slow receiver must
            // not reserve the whole pool. Subscription teardown bypasses it.
            if (pool != null)
            {
                await pool.WaitAsync(token).ConfigureAwait(false);
                acquired = true;
            }
            await Task.Run(work, token).ConfigureAwait(false);
        }
        finally
        {
            // Publish the handoff and retire the former owner atomically. Otherwise a fast waiter
            // can complete and report the lane as busy before the previous owner decrements Users.
            lock (sync)
            {
                if (acquired) pool!.Release();
                if (entered) lane.Signal.Release();
                if (--lane.Users == 0)
                {
                    gates.Remove(bus);
                    lane.Dispose();
                    if (gates.Count == 0)
                    {
                        capacity?.Dispose();
                        capacity = null;
                        idle?.TrySetResult();
                        idle = null;
                    }
                }
            }
        }
    }
}
