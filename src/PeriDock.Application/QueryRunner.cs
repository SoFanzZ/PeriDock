using PeriDock.Core;

namespace PeriDock.Application;

/// <summary>Serialize the real work, including late operations whose caller has already timed out.</summary>
public sealed class QueryRunner(TimeSpan timeout)
{
    private sealed class Lane : IDisposable
    {
        public readonly SemaphoreSlim Signal = new(1, 1);
        public int Users;
        public void Dispose() => Signal.Dispose();
    }

    private readonly object sync = new();
    private readonly Dictionary<string, Lane> gates = [];
    public int ActiveBuses { get { lock (sync) return gates.Count; } }

    public async Task<T> RunAsync<T>(string bus, Func<CancellationToken, Task<T>> work, CancellationToken session)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(session);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;
        var actual = ExecuteAsync(bus, work, session, token);
        try { return await actual.WaitAsync(token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            _ = ObserveLateAsync(actual);
            if (!session.IsCancellationRequested) throw new DeviceException(Failure.Timeout);
            throw;
        }
    }

    private async Task<T> ExecuteAsync<T>(string bus, Func<CancellationToken, Task<T>> work,
        CancellationToken session, CancellationToken token)
    {
        Lane lane;
        lock (sync)
        {
            if (!gates.TryGetValue(bus, out lane!)) gates.Add(bus, lane = new());
            lane.Users++;
        }
        try
        {
            await lane.Signal.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(async () =>
                {
                    // CancelAsync marks the parent immediately. Its linked deadline callback can run later.
                    session.ThrowIfCancellationRequested();
                    token.ThrowIfCancellationRequested();
                    return await work(token).ConfigureAwait(false);
                }).ConfigureAwait(false);
            }
            finally { lane.Signal.Release(); }
        }
        finally
        {
            // The real worker (not the timed-out caller) and all queued jobs retain a reference.
            lock (sync)
            {
                if (--lane.Users == 0)
                {
                    gates.Remove(bus);
                    lane.Dispose();
                }
            }
        }
    }

    private static async Task ObserveLateAsync<T>(Task<T> actual)
    {
        try
        {
            if (await actual.ConfigureAwait(false) is IAsyncDisposable resource)
                await resource.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception) { /* The caller has already recorded timeout/cancellation. */ }
    }
}
