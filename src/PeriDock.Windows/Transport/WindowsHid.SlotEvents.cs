using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid : IReceiverSlotEvents
{
    IAsyncDisposable? IReceiverSlotEvents.ListenForSlotLinks(Endpoint receiver, Action<ReceiverSlotLink> publish,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady || HidPlus.NotificationPort(receiver) is not { } port) return null;
        // Serialize setup with other clients. The independent read-only handle
        // doesn't issue commands or hold the command lease between queries.
        using var setup = Claim(receiver);
        var handle = OpenChecked(discovery.ResolveHid(port.HandleKey), port, receiver.Name, readOnly: true);
        try
        {
            token.ThrowIfCancellationRequested();
            if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
            var input = new FileStream(handle, FileAccess.Read, 1, isAsync: true);
            return new SlotLinkInput(input, port.Pid, publish, () => discovery.HidWatchReady, TimeProvider.System);
        }
        catch { handle.Dispose(); throw; }
    }
}

internal sealed class SlotLinkInput : IStatusSubscription
{
    private readonly CancellationTokenSource stop = new();
    private int disposed;
    public Task<Failure> Completion { get; }

    internal SlotLinkInput(Stream stream, ushort product, Action<ReceiverSlotLink> publish,
        Func<bool> watchReady, TimeProvider time)
    {
        Completion = Task.Run(async () =>
        {
            try
            {
                await using var input = stream;
                var frame = new byte[7];
                long start = time.GetTimestamp();
                int burst = 0;
                while (!stop.IsCancellationRequested && watchReady())
                {
                    // One cancellable read. No timer, keepalive or attempt to
                    // enable events for a receiver that isn't publishing them.
                    int count = await input.ReadAsync(frame, stop.Token).ConfigureAwait(false);
                    if (stop.IsCancellationRequested || !watchReady()) break;
                    if (count == 0) return Failure.Disconnected;
                    if (count != frame.Length) return Failure.InvalidReport;
                    if (time.GetElapsedTime(start) >= TimeSpan.FromSeconds(1))
                    {
                        start = time.GetTimestamp();
                        burst = 0;
                    }
                    if (++burst > 256) return Failure.Busy;
                    if (HidPlus.DecodeLink(product, frame) is { } hint) publish(hint);
                }
                return stop.IsCancellationRequested ? Failure.None : Failure.PreviewDisabled;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return Failure.None; }
            catch (Exception error) { return DeviceErrors.From(error); }
        });
    }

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
