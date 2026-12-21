using System.Globalization;
using PeriDock.Application;

namespace PeriDock.Benchmarks;

// A timed-out physical operation can finish just before a very fast queued request.
// Exercise the race without an actual transport, sleeps, or an artificial delay in production code.
internal static class ReceiverHandoff
{
    internal static async Task RunAsync(bool stress)
    {
        int rounds = stress ? 200_000 : 4096;
        var runner = new QueryRunner(TimeSpan.FromSeconds(10));
        for (int round = 0; round < rounds; round++)
        {
            using var stop = new CancellationTokenSource();
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            var old = runner.RunAsync("same", _ => { entered.SetResult(); return pending.Task; }, stop.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            var next = runner.RunAsync("same", _ => Task.FromResult(42), CancellationToken.None);
            await stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await old.ConfigureAwait(false);
                throw new InvalidOperationException("Canceled caller consumed a late result.");
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }

            if (runner.ActiveBuses != 1 || next.IsCompleted)
                throw new InvalidOperationException("A queued operation overlapped its predecessor.");
            pending.SetResult(7);
            if (await next.ConfigureAwait(false) != 42 || runner.ActiveBuses != 0)
                throw new InvalidOperationException("Retired receiver still counted after handoff.");

            if (round % 300 != 0) continue;
            await Task.WhenAll(Enumerable.Range(0, 256).Select(i => runner.RunAsync(
                i.ToString(CultureInfo.InvariantCulture), _ => Task.FromResult(73), CancellationToken.None)))
                .ConfigureAwait(false);
            if (runner.ActiveBuses != 0) throw new InvalidOperationException("Batch still counted.");
        }
        Console.WriteLine($"Verified {rounds} synthetic handoffs including canceled owners and late completions.");
    }
}
