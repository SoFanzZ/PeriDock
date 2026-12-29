using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid : IHidPlusTransport
{
    IHidPlusSession IHidPlusTransport.OpenHidPlus(Endpoint endpoint)
    {
        if (!endpoint.PreviewProtocol || !discovery.HidWatchReady)
            throw new DeviceException(Failure.PreviewDisabled);
        if (HidCatalog.Match(endpoint) is not
            { Protocol: HidProtocol.HidPlus or HidProtocol.HidPlusAudio, Companion: { } second } target ||
            target.Link != endpoint.Link || target.Collection.Interface != second.Interface ||
            target.Collection.HandleKey == second.HandleKey)
            throw new DeviceException(Failure.Unsupported);
        byte address = HidPlus.Address(endpoint, target);
        if (endpoint.AutomaticRead) GuardAutomaticAccess(endpoint, target.Protocol);
        bool verifyReports = endpoint.AutomaticRead || HidPlus.IsFamilyCable(target);

        FileStream OpenStream(HidInterface port, bool write)
        {
            var handle = OpenChecked(discovery.ResolveHid(port.HandleKey), port, endpoint.Name, readOnly: !write,
                expectedStatusReport: verifyReports ? port.DedicatedReport : null);
            try { return new FileStream(handle, write ? FileAccess.ReadWrite : FileAccess.Read, 1, isAsync: true); }
            catch { handle.Dispose(); throw; }
        }

        var primary = OpenStream(target.Collection, true);
        try
        {
            // The second audio collection is only a descriptor check. It is not
            // an HID++ short channel and must never be opened for read or write.
            if (target.Protocol == HidProtocol.HidPlusAudio)
                return new HidPlusStreams(primary, target.Collection.InputLength, null, 0,
                    () => discovery.HidWatchReady, address, target.Collection.Pid, traffic: traffic);
            bool localChecks = endpoint.AutomaticRead && address == 1 && HidPlus.RequiresReceiverCheck(target.Collection.Pid);
            var companion = OpenStream(second, localChecks);
            return new HidPlusStreams(primary, target.Collection.InputLength, companion, second.InputLength,
                () => discovery.HidWatchReady, address, target.Collection.Pid, endpoint.AutomaticRead, traffic);
        }
        catch { primary.Dispose(); throw; }
    }
}

// The reply can land on either of the two vendor collections. Keep both handles open
// through a single exchange sequence. Cancel and drain the other read before reusing it.
internal sealed class HidPlusStreams(Stream primary, int primarySize, Stream? companion, int companionSize,
    Func<bool> watchReady, byte address, ushort product, bool automatic = false, HidTraffic? traffic = null) : IHidPlusSession
{
    private int stopped;
    private int localChecks = automatic && address == 1 && HidPlus.RequiresReceiverCheck(product) ? 2 : 0;

    public async Task<ReadOnlyMemory<byte>> ExchangeAsync(HidPlus.Request request, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref stopped) != 0, this);
        token.ThrowIfCancellationRequested();
        if (!watchReady()) throw new DeviceException(Failure.PreviewDisabled);
        if (request.IsReceiverCheck)
        {
            // No other address, register, slot, or order is legal on the
            // secondary stream. Never probe a device before both checks pass.
            if (companion == null || primarySize != 20 || companionSize != 7 || localChecks == 0 ||
                request.Data.Span is not [0x10, 0xff, 0x83, 0xb5, var sub, 0, 0] ||
                sub != (localChecks == 2 ? 3 : 0x20))
                throw new DeviceException(Failure.Unsupported);
        }
        else if (localChecks != 0 || request.Data.Length != primarySize || request.Data.Span[1] != address || (companion == null
                ? primarySize != 20 || companionSize != 0 || request.Data.Span[1] != 0xff
                : (primarySize, companionSize) is not ((7, 20) or (20, 7))))
            throw new DeviceException(Failure.Unsupported);

        using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
        wait.CancelAfter(TimeSpan.FromMilliseconds(request.IsPing ? 2100 : 1200));
        try
        {
            var output = request.IsReceiverCheck ? companion! : primary;
            traffic?.Output();
            await output.WriteAsync(request.Data, wait.Token).ConfigureAwait(false);
            var a = ReceiveAsync(primary, primarySize, request, wait.Token);
            if (companion == null)
            {
                var reply = await a.ConfigureAwait(false);
                wait.Token.ThrowIfCancellationRequested();
                if (!watchReady()) throw new DeviceException(Failure.PreviewDisabled);
                return reply;
            }
            var b = ReceiveAsync(companion, companionSize, request, wait.Token);
            var done = await Task.WhenAny(a, b).ConfigureAwait(false);
            try
            {
                var reply = await done.ConfigureAwait(false);
                wait.Token.ThrowIfCancellationRequested();
                if (!watchReady()) throw new DeviceException(Failure.PreviewDisabled);
                if (request.IsReceiverCheck)
                {
                    request.Check(reply.Span);
                    localChecks--;
                }
                return reply;
            }
            finally
            {
                await wait.CancelAsync().ConfigureAwait(false);
                try { await (done == a ? b : a).ConfigureAwait(false); }
                catch (OperationCanceledException) when (wait.IsCancellationRequested) { }
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Timeout);
        }
    }

    private async Task<ReadOnlyMemory<byte>> ReceiveAsync(Stream input, int length, HidPlus.Request request,
        CancellationToken token)
    {
        var frame = new byte[length];
        for (var n = 0; n < 24; n++)
        {
            var count = await input.ReadAsync(frame, token).ConfigureAwait(false);
            if (count == 0) throw new DeviceException(Failure.Disconnected);
            if (count != length) throw new DeviceException(Failure.InvalidReport);
            // A disconnect notification may arrive before a delayed response,
            // even on the second handle or before the optional observer opens.
            if (length == 7 && frame[1] == address && HidPlus.DecodeLink(product, frame) is { Online: false })
                throw new DeviceException(Failure.Disconnected);
            if (request.Matches(frame)) return frame;
            // While reading automatically, a non-notification reply for
            // another client takes precedence. Never follow its feature index.
            if (automatic && frame[0] == (length == 7 ? 0x10 : 0x11) &&
                (frame[2] >= 0x80 || (frame[3] & 15) != 0))
                throw new DeviceException(Failure.Busy);
        }
        throw new DeviceException(Failure.InvalidReport);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        try { await primary.DisposeAsync().ConfigureAwait(false); }
        finally { if (companion != null) await companion.DisposeAsync().ConfigureAwait(false); }
    }
}
