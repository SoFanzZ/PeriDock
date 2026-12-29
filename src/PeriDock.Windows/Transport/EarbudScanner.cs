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
        return results is [var one] ? one : null;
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
        public TaskCompletionSource<Failure> AutomaticEnd { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task? OriginalWindow { get; set; }
        public long? InspectionStart { get; set; }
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
            // Only one explicit inspection can lengthen an automatic scan. Further
            // clicks must respect the cooldown, even when a watcher already exists.
            if (start || inspect)
            {
                var previous = inspect ? lastInspection : lastAutomatic;
                if (previous.HasValue && time.GetElapsedTime(previous.Value) < TimeSpan.FromSeconds(inspect ? 4 : 45))
                    throw new DeviceException(inspect ? Failure.Busy : Failure.Pending);
            }
            scan = running ??= new();
            if (scan.Stop.Task.IsCompleted || scan.OriginalWindow is { IsCompleted: true } || scan.Readers.Count >= 16 ||
                inspect && scan.InspectionStart.HasValue)
                throw new DeviceException(inspect ? Failure.Busy : Failure.Pending);
            scan.Readers.Add(request);
            if (inspect) scan.InspectionStart = lastInspection = time.GetTimestamp();
            else lastAutomatic = time.GetTimestamp();
            if (start) scan.Result = Task.Run(() => RunAsync(scan));
        }
        try
        {
            var completion = inspect ? scan.Result : Task.WhenAny(scan.Result, scan.AutomaticEnd.Task).Unwrap();
            var result = await completion.WaitAsync(token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (result != Failure.None) throw new DeviceException(result);
            lock (sync) return request.Results(time.GetUtcNow());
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
        using var limit = new CancellationTokenSource(Window + Window, time);
        try
        {
            Task original;
            lock (sync)
            {
                if (scan.Stop.Task.IsCompleted) return Failure.None;
                original = scan.OriginalWindow = Task.Delay(Window, time, limit.Token);
            }
            var listening = receive(packet =>
            {
                lock (sync)
                {
                    if (running != scan || limit.IsCancellationRequested) return;
                    var now = time.GetUtcNow();
                    bool inspecting = scan.InspectionStart is long start && time.GetElapsedTime(start) < Window;
                    foreach (var reader in scan.Readers)
                        if (reader.Inspect ? inspecting : !original.IsCompleted) reader.Observe(packet, now);
                }
            }, limit.Token);
            if (await Task.WhenAny(listening, scan.Stop.Task, original).ConfigureAwait(false) == original)
            {
                // Keep the same passive watcher only for the remaining part of
                // the manual window. Automatic observations end at the original
                // deadline, and no new reader can prolong this final segment.
                Task? tail = null;
                lock (sync)
                {
                    var remaining = scan.InspectionStart is long start && scan.Readers.Any(r => r.Inspect)
                        ? Window - time.GetElapsedTime(start) : TimeSpan.Zero;
                    if (remaining > TimeSpan.Zero)
                    {
                        tail = Task.Delay(remaining, time, limit.Token);
                        scan.AutomaticEnd.TrySetResult(Failure.None);
                    }
                }
                if (tail != null) await Task.WhenAny(listening, scan.Stop.Task, tail).ConfigureAwait(false);
            }
            if (!listening.IsCompleted)
                await limit.CancelAsync().ConfigureAwait(false);
            await listening.ConfigureAwait(false);
            return Failure.None;
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested) { return Failure.None; }
        catch (Exception e) { return DeviceErrors.From(e); }
        finally
        {
            lock (sync) if (running == scan) running = null;
            if (!limit.IsCancellationRequested) await limit.CancelAsync().ConfigureAwait(false);
        }
    }

    private sealed class Request(Endpoint target, bool inspect, DateTimeOffset started)
    {
        internal bool Inspect => inspect;
        private readonly Dictionary<(string Sender, bool Public), EarbudBroadcast> nearby = [];
        private EarbudBroadcast? exact;
        private bool conflict;
        private EarbudPacket? candidate;
        private bool repeated, ambiguous;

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
            if (packet.Strength is < -75 or > 20 ||
                target.AppleModel.HasValue && report.AppleModel != target.AppleModel) return;
            if (!inspect)
            {
                ConsiderNearby(packet, at);
                return;
            }
            var key = (packet.Sender, packet.Public);
            // No cross-frame splicing. A later report missing the case must
            // not be decorated with another message's stale case percentage.
            if (nearby.TryGetValue(key, out var old) ? at >= old.Cells[0].SampledAt : nearby.Count < 8)
                nearby[key] = report;
        }

        // A rotating address never becomes the paired address. Only retain one
        // possible radio for this scan, never stitch the two sides or a case
        // together. An equally plausible second sender vetoes even a strong one.
        private void ConsiderNearby(EarbudPacket packet, DateTimeOffset at)
        {
            var model = packet.Report.AppleModel;
            if (ambiguous || !EarbudModels.MatchesPreview(target, model)) return;
            if (packet.Public || packet.Strength > 0)
            {
                // A different public address or an unusable signal is not a
                // candidate. Do not suggest another simultaneous radio instead.
                ambiguous = true;
                return;
            }
            if (candidate is { } prior)
            {
                if (prior.Sender != packet.Sender || model != prior.Report.AppleModel)
                {
                    ambiguous = true;
                    return;
                }
                if (at <= prior.Report.Cells[0].SampledAt) return;
                // Repeated messages must still agree, even for a strong radio.
                repeated = false;
                foreach (var cell in packet.Report.Cells)
                    foreach (var other in prior.Report.Cells)
                        if (cell.Position == other.Position && cell.Percent is int level && other.Percent is int earlier)
                        {
                            if (Math.Abs(level - earlier) > (model.HasValue ? 10 : 2)) ambiguous = true;
                            else repeated = true;
                        }
            }
            candidate = packet;
        }

        internal EarbudSignal[] Results(DateTimeOffset now)
        {
            if (now < started || now - started > TimeSpan.FromSeconds(4)) return [];
            if (exact != null && !conflict) return [exact.Signal(true)];
            if (!inspect && !ambiguous && !conflict && candidate is { Strength: >= -70 } near &&
                (repeated || target.AppleModel.HasValue && near.Strength >= -60 ||
                 StrongProPreview(near)))
                return [near.Report.Signal(false)];
            return inspect ? nearby.Values.OrderByDescending(r => r.Cells[0].SampledAt)
                .Select(r => r.Signal(false)).ToArray() : [];
        }

        // Windows can expose only the family name for paired AirPods Pro.
        // A single strong, unambiguous two-bud packet can be shown as a
        // nearby estimate. A matching name never makes it a verified sample.
        private bool StrongProPreview(EarbudPacket packet) =>
            target.AppleModel == null && packet.Strength is >= -55 and < 0 &&
            target.Name.Trim().Equals("AirPods Pro", StringComparison.OrdinalIgnoreCase) &&
            packet.Report.AppleModel is 0x200e or 0x2014 or 0x2024 or 0x2027 &&
            packet.Report.Cells.Any(c => c.Position == BatteryPosition.Left) &&
            packet.Report.Cells.Any(c => c.Position == BatteryPosition.Right);
    }
}
