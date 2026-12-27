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
            !HidCatalog.IsListenOnly(target.Protocol) || target.Link != endpoint.Link || target.Collection.Page < 0xff00)
            throw new DeviceException(Failure.Unsupported);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        if (request.FollowUp != null || request.Exchange != HidExchange.Listen || !Fits(target.Collection, request))
            throw new DeviceException(Failure.Unsupported);

        var claim = Claim(endpoint);
        try
        {
            var input = target.Collection;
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
        var request = PassiveStatus.Listen(target.Protocol);
        var buffer = new byte[request.ReplyLength];
        var start = time.GetTimestamp();
        int burst = 0;
        bool silent = false;
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(stop);
            if (!silent) wait.CancelAfter(quiet);
            Observation? previous = null;
            long published = 0;
            try
            {
                while (true)
                {
                    wait.Token.ThrowIfCancellationRequested();
                    if (!watchReady()) return Failure.PreviewDisabled;
                    int length = await input.ReadAsync(buffer, wait.Token).ConfigureAwait(false);
                    wait.Token.ThrowIfCancellationRequested();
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
                    // Only actual status frames refresh the silence deadline. A timeout
                    // clears the presentation once and leaves one cancellable read pending.
                    silent = sample.Error != Failure.None;
                    // Explicit offline and pending states already hide the reading. Let
                    // those states stand until a new status arrives instead of timing out.
                    wait.CancelAfter(silent ? Timeout.InfiniteTimeSpan : quiet);
                    if (previous != null && SameStatus(previous, sample) &&
                        time.GetElapsedTime(published, stamp) < TimeSpan.FromMinutes(2)) continue;
                    update(sample);
                    previous = sample;
                    published = stamp;
                }
            }
            catch (OperationCanceledException) when (!stop.IsCancellationRequested && wait.IsCancellationRequested)
            {
                if (!watchReady()) return Failure.PreviewDisabled;
                update(Observation.Fault(Failure.Timeout, LinkState.NoResponse));
                silent = true;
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
