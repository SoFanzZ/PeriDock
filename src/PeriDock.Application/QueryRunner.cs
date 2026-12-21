using System.Collections.Concurrent;
using PeriDock.Core;

namespace PeriDock.Application;

/// <summary>Serialize the real work, including late operations whose caller has already timed out.</summary>
public sealed class QueryRunner(TimeSpan timeout)
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> gates = new();

    public async Task<T> RunAsync<T>(string bus, Func<CancellationToken, Task<T>> work, CancellationToken session)
    {
        var gate = gates.GetOrAdd(bus, _ => new SemaphoreSlim(1, 1));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(session);
        deadline.CancelAfter(timeout);
        var token = deadline.Token;
        try
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            var actual = Task.Run(async () =>
            {
                try
                {
                    // CancelAsync marks the parent immediately. Its linked deadline callback can run later.
                    session.ThrowIfCancellationRequested();
                    token.ThrowIfCancellationRequested();
                    return await work(token).ConfigureAwait(false);
                }
                finally { gate.Release(); }
            });
            try { return await actual.WaitAsync(token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                _ = ObserveLateAsync(actual);
                throw;
            }
        }
        catch (OperationCanceledException) when (!session.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Timeout);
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
