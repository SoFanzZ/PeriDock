using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid : IPassiveHidTransport
{
    IStatusSubscription IPassiveHidTransport.Listen(Endpoint endpoint, Action<Observation> update,
        TimeProvider time, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!endpoint.PreviewProtocol || !endpoint.ListenOnly || !discovery.HidWatchReady)
            throw new DeviceException(Failure.PreviewDisabled);
        if (HidCatalog.Match(endpoint) is not { RequiresPreview: true } target ||
            !HidCatalog.IsListenOnly(target) || target.Link != endpoint.Link || target.Collection.Page < 0xff00)
            throw new DeviceException(Failure.Unsupported);
        var input = target.PushOnly ? PushBattery.Input(target) : target.Collection;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        if (request.FollowUp != null || request.Exchange != HidExchange.Listen || request.Payload.Length != 0 ||
            input.Page < 0xff00 || !Fits(input, request))
            throw new DeviceException(Failure.Unsupported);

        var claim = Claim(endpoint);
        try
        {
            // An automatic legacy receiver may have a 10-byte settings sibling.
            // Recheck the 7-byte channel's dedicated ID on the actual handle.
            var handle = OpenChecked(discovery.ResolveHid(input.HandleKey), input, endpoint.Name, readOnly: true,
                expectedStatusReport: target.Protocol == HidProtocol.RapooLegacy && target.AutoReadCandidate
                    ? input.DedicatedReport : null);
            try
            {
                token.ThrowIfCancellationRequested();
                if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
                var stream = new FileStream(handle, FileAccess.Read, 1, isAsync: true);
                return new PassiveInput(stream, claim, target, update, () => discovery.HidWatchReady, time);
            }
            catch { handle.Dispose(); throw; }
        }
        catch { claim.Dispose(); throw; }
    }
}

internal sealed class PassiveInput : IStatusSubscription
{
    private readonly CancellationTokenSource stop = new();
    private int disposed;
    public Task<Failure> Completion { get; }

    internal PassiveInput(Stream stream, IDisposable claim, HidTarget target, Action<Observation> update,
        Func<bool> watchReady, TimeProvider time, TimeSpan? quiet = null)
    {
        Completion = Task.Run(async () =>
        {
            try
            {
                using var ownership = claim;
                await using var input = stream;
                return await PumpAsync(input, target, update, watchReady, time,
                    quiet ?? PassiveStatus.QuietInterval(target), stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return Failure.None; }
            catch (Exception error) { return DeviceErrors.From(error); }
        });
    }

    private static async Task<Failure> PumpAsync(Stream input, HidTarget target, Action<Observation> update,
        Func<bool> watchReady, TimeProvider time, TimeSpan quiet, CancellationToken stop)
    {
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        if (request.Exchange != HidExchange.Listen || request.Payload.Length != 0) return Failure.Unsupported;
        var buffer = new byte[request.ReplyLength];
        long start = time.GetTimestamp(), last = start, published = 0;
        int burst = 0;
        bool silent = false;
        Observation? previous = null;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        Task? timeout = Task.Delay(quiet, time, lifetime.Token);
        Task<int>? pending = null;
        try
        {
            while (true)
            {
                stop.ThrowIfCancellationRequested();
                if (!watchReady()) return Failure.PreviewDisabled;
                // Silence is a UI deadline, not a transport failure. Never cancel
                // the one outstanding read at the boundary: it may already contain
                // the first (and only) status frame after the peripheral wakes.
                pending ??= input.ReadAsync(buffer, lifetime.Token).AsTask();
                if (timeout != null)
                {
                    if (!pending.IsCompleted && !timeout.IsCompleted)
                        await Task.WhenAny(pending, timeout).ConfigureAwait(false);
                    stop.ThrowIfCancellationRequested();
                    if (timeout.IsCompleted)
                    {
                        if (!watchReady()) return Failure.PreviewDisabled;
                        // Coalesce deadline resets. A burst of valid status reports
                        // needs just one timer, and a quiet stream needs none.
                        var remaining = quiet - time.GetElapsedTime(last);
                        timeout = !silent && remaining > TimeSpan.Zero
                            ? Task.Delay(remaining, time, lifetime.Token) : null;
                        if (!silent && timeout == null)
                        {
                            silent = true;
                            previous = null;
                            update(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
                        }
                        continue;
                    }
                }
                int length = await pending.ConfigureAwait(false);
                pending = null;
                stop.ThrowIfCancellationRequested();
                if (!watchReady()) return Failure.PreviewDisabled;
                if (length == 0) return Failure.Disconnected;
                if (length != buffer.Length) return Failure.InvalidReport;
                long stamp = time.GetTimestamp();
                if (time.GetElapsedTime(start, stamp) >= TimeSpan.FromSeconds(1))
                {
                    start = stamp;
                    burst = 0;
                }
                // A high-rate channel is not the low-frequency status feed we expect.
                if (++burst > 256) return Failure.InvalidReport;
                if (!request.IsReply(buffer)) continue;
                var sample = PassiveStatus.Decode(target, buffer, time.GetUtcNow());
                if (sample.Error == Failure.InvalidReport) continue;
                // An explicit offline/pending report already hides the level.
                // Only a valid new frame can rearm the silence deadline.
                silent = sample.Error != Failure.None;
                if (!silent)
                {
                    last = stamp;
                    timeout ??= Task.Delay(quiet, time, lifetime.Token);
                }
                if (previous != null && SameStatus(previous, sample) &&
                    time.GetElapsedTime(published, stamp) < TimeSpan.FromMinutes(2)) continue;
                update(sample);
                previous = sample;
                published = stamp;
            }
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            // Losing the watcher at a deadline may leave real I/O in progress.
            // Drain that read before returning its interface and ownership claim.
            if (pending != null)
            {
                try { await pending.ConfigureAwait(false); }
                catch (Exception) { /* Preserve the original terminal reason. */ }
            }
        }
    }

    private static bool SameStatus(Observation a, Observation b) =>
        a.State == b.State && a.Error == b.Error && a.Cells.Count == b.Cells.Count &&
        (a.Cells.Count == 0 || a.Cells.Count == 1 && a.Cells[0].Percent == b.Cells[0].Percent &&
            a.Cells[0].Charge == b.Cells[0].Charge && a.Cells[0].Tier == b.Cells[0].Tier);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            try { await stop.CancelAsync().ConfigureAwait(false); }
            finally
            {
                await Completion.ConfigureAwait(false);
                stop.Dispose();
            }
        }
        else await Completion.ConfigureAwait(false);
    }
}
