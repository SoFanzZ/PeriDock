using PeriDock.Adapters;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

internal readonly record struct EarbudPacket(string Sender, bool Public, short Strength, EarbudBroadcast Report);

// One bounded passive scan shared by simultaneous readers. Each consumer has
// its own start time and identity check. Nothing survives into the next scan.
public sealed class EarbudScanner : IEarbudBatterySource
{
    private readonly object sync = new();
    private readonly TimeProvider time;
    private readonly Func<Action<EarbudPacket>, CancellationToken, Task> receive;
    private Scan? running;
    private long? lastAutomatic, lastInspection;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    internal EarbudScanner(TimeProvider time, Func<Action<EarbudPacket>, CancellationToken, Task>? receive = null)
    {
        this.time = time;
        this.receive = receive ?? EarbudWatcher.ListenAsync;
    }

    public async Task<EarbudSignal?> ReadAsync(Endpoint endpoint, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!IEarbudBatterySource.CanRead(endpoint)) return null;
        var results = await CollectAsync(endpoint, false, token).ConfigureAwait(false);
        return results is [{ Verified: true } one] ? one : null;
    }

    // Explicit UI inspection only. Unverified readings never become device
    // observations, never enter history, and do not authorize a future match.
    public Task<IReadOnlyList<EarbudSignal>> InspectAsync(Endpoint endpoint, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (endpoint is not { IsBluetooth: true, Kind: DeviceKind.Headset, Connection: LinkState.Online })
            return Task.FromResult<IReadOnlyList<EarbudSignal>>([]);
        return CollectAsync(endpoint, true, token);
    }

    private sealed class Scan
    {
        public TaskCompletionSource Stop { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public HashSet<Request> Readers { get; } = [];
        public Task<Failure> Result { get; set; } = null!;
    }

    private async Task<IReadOnlyList<EarbudSignal>> CollectAsync(Endpoint endpoint, bool inspect, CancellationToken token)
    {
        Scan scan;
        var request = new Request(endpoint, inspect, time.GetUtcNow());
        lock (sync)
        {
            bool start = running == null;
            if (start)
            {
                var previous = inspect ? lastInspection : lastAutomatic;
                if (previous.HasValue && time.GetElapsedTime(previous.Value) < TimeSpan.FromSeconds(inspect ? 4 : 45))
                    throw new DeviceException(inspect ? Failure.Busy : Failure.Pending);
                running = new();
            }
            scan = running!;
            if (scan.Stop.Task.IsCompleted || scan.Readers.Count >= 16)
                throw new DeviceException(inspect ? Failure.Busy : Failure.Pending);
            scan.Readers.Add(request);
            if (inspect) lastInspection = time.GetTimestamp();
            else lastAutomatic = time.GetTimestamp();
            if (start) scan.Result = Task.Run(() => RunAsync(scan));
        }
        try
        {
            var result = await scan.Result.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (result != Failure.None) throw new DeviceException(result);
            return request.Results(time.GetUtcNow());
        }
        finally
        {
            bool last;
            lock (sync)
            {
                scan.Readers.Remove(request);
                last = scan.Readers.Count == 0;
                if (last) scan.Stop.TrySetResult();
            }
            if (last) await scan.Result.ConfigureAwait(false);
        }
    }

    private async Task<Failure> RunAsync(Scan scan)
    {
        using var limit = new CancellationTokenSource(Window, time);
        try
        {
            if (scan.Stop.Task.IsCompleted) return Failure.None;
            var listening = receive(packet =>
            {
                lock (sync)
                {
                    if (running != scan || limit.IsCancellationRequested) return;
                    var now = time.GetUtcNow();
                    foreach (var reader in scan.Readers) reader.Observe(packet, now);
                }
            }, limit.Token);
            if (await Task.WhenAny(listening, scan.Stop.Task).ConfigureAwait(false) != listening)
                await limit.CancelAsync().ConfigureAwait(false);
            await listening.ConfigureAwait(false);
            return Failure.None;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested) { return Failure.None; }
        catch (Exception e) { return DeviceErrors.From(e); }
        finally
        {
            lock (sync) if (running == scan) running = null;
        }
    }

    private sealed class Request(Endpoint target, bool inspect, DateTimeOffset started)
    {
        private readonly Dictionary<(string Sender, bool Public), EarbudBroadcast> nearby = [];
        private EarbudBroadcast? exact;
        private bool conflict;

        internal void Observe(EarbudPacket packet, DateTimeOffset now)
        {
            var report = packet.Report;
            if (report.Cells.Count == 0 || report.Cells[0].SampledAt is not { } at ||
                at < started || at > now || packet.Sender.Length != 32) return;
            bool addressed = packet.Public && packet.Sender == target.RadioHint;
            if (addressed)
            {
                if (target.AppleModel.HasValue && target.AppleModel != report.AppleModel ||
                    exact != null && exact.AppleModel != report.AppleModel)
                {
                    conflict = true;
                    return;
                }
                if (exact == null || at >= exact.Cells[0].SampledAt) exact = report;
                return;
            }
            if (!inspect || packet.Strength is < -75 or > 20 ||
                target.AppleModel.HasValue && report.AppleModel != target.AppleModel) return;
            var key = (packet.Sender, packet.Public);
            // No cross-frame splicing. A later report missing the case must
            // not be decorated with another message's stale case percentage.
            if (nearby.TryGetValue(key, out var old) ? at >= old.Cells[0].SampledAt : nearby.Count < 8)
                nearby[key] = report;
        }

        internal EarbudSignal[] Results(DateTimeOffset now)
        {
            if (now < started || now - started > TimeSpan.FromSeconds(4)) return [];
            if (exact != null && !conflict) return [exact.Signal(true)];
            return inspect ? nearby.Values.OrderByDescending(r => r.Cells[0].SampledAt)
                .Select(r => r.Signal(false)).ToArray() : [];
        }
    }
}
