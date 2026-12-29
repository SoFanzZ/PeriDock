using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid : IRazerTransport
{
    IRazerMailbox IRazerTransport.OpenRazer(Endpoint device)
    {
        if (!device.PreviewProtocol || !discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
        if (HidCatalog.Match(device) is not { Protocol: HidProtocol.RazerFeature, RequiresPreview: true } target ||
            target.Link != device.Link || !IsRazerMailbox(target.Collection))
            throw new DeviceException(Failure.Unsupported);
        if (device.AutomaticRead && (!device.AutoReadCandidate || device.Key.Slot is not (null or 1) ||
            device.Key.Child != null || device.ReceiverSlots != 0 ||
            !RazerStatus.AdmitsAutomaticRead(target))) throw new DeviceException(Failure.PreviewDisabled);
        GuardAutomaticAccess(device, target.Protocol);
        var port = target.Collection;
        // Feature control transfers only. Do not request keyboard/mouse read-write access,
        // and never pass this handle to a FileStream or to the generic output transport.
        var handle = OpenChecked(discovery.ResolveHid(port.HandleKey), port, device.Name, metadataOnly: true);
        return new RazerMailbox(handle, port.Pid, device.AutomaticRead, () => discovery.HidWatchReady, traffic);
    }

    internal static bool IsRazerMailbox(HidInterface port) =>
        port is { Vid: 0x1532, FeatureLength: RazerStatus.Size, OutputLength: 0 } &&
        port is { Page: 1, Usage: 2, Interface: 0 } or { Page: 0x0c, Usage: 1, Interface: 3, InputLength: 0 };

    // A new handle belongs to exactly one admitted operation. No repeated
    // SetFeature after a timeout, no second getter through an automatic grant.
    internal static bool AdmitRazerRequest(ushort product, bool automatic, RazerStatus.Request request, ref int used) =>
        request.Pid == product && (!automatic || request.IsBattery && Interlocked.Exchange(ref used, 1) == 0);

    private sealed class RazerMailbox(SafeFileHandle handle, ushort product, bool automatic, Func<bool> ready,
        HidTraffic? counters) : IRazerMailbox
    {
        private int used;

        public async Task<ReadOnlyMemory<byte>> ReadAsync(RazerStatus.Request request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!AdmitRazerRequest(product, automatic, request, ref used)) throw new DeviceException(Failure.Unsupported);
            if (!ready()) throw new DeviceException(Failure.PreviewDisabled);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromMilliseconds(1200));
            using var cancel = deadline.Token.Register(() => CancelIoEx(handle, 0));
            try
            {
                deadline.Token.ThrowIfCancellationRequested();
                TransferFeature(handle, request.Create(), send: true, counters);
                await Task.Delay(request.DelayMs, deadline.Token).ConfigureAwait(false);
                if (!ready()) throw new DeviceException(Failure.PreviewDisabled);
                var response = new byte[RazerStatus.Size];
                TransferFeature(handle, response, send: false, counters);
                deadline.Token.ThrowIfCancellationRequested();
                if (!ready()) throw new DeviceException(Failure.PreviewDisabled);
                return response;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new DeviceException(Failure.Timeout);
            }
        }

        public void Dispose() => handle.Dispose();
    }
}
