using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid(WindowsDiscovery discovery) : IStatusTransport
{
    // The desktop and standalone probe can run concurrently. Creation is atomic and the last handle
    // closes the lease even after a crash. No thread owns the mutex across an await.
    public IDisposable Claim(Endpoint endpoint)
    {
        var name = @"Local\PeriDock.Hid." + DeviceNames.Key(endpoint.BusId);
        var lease = new Mutex(initiallyOwned: false, name, out var created);
        if (created) return lease;
        lease.Dispose();
        throw new DeviceException(Failure.Busy);
    }

    public async Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var target = HidCatalog.Match(endpoint) ?? throw new DeviceException(Failure.Unsupported);
        if (target.RequiresPreview && (!endpoint.PreviewProtocol || !discovery.HidWatchReady))
            throw new DeviceException(Failure.PreviewDisabled);
        var request = HidCatalog.Request(target, query);
        var iface = target.Collection;
        bool feature = request.Exchange == HidExchange.Feature;
        bool safeCollection = iface.Page >= 0xff00 ||
            (target.Protocol == HidProtocol.NuPhy && iface is { Page: 1, Usage: 0, Interface: 1 });
        if (!safeCollection || request.Payload.Length != (feature ? iface.FeatureLength : iface.OutputLength) ||
            request.ReplyLength != (feature ? iface.FeatureLength : iface.InputLength))
            throw new DeviceException(Failure.Unsupported);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(800));
        var ct = deadline.Token;
        using var handle = OpenChecked(discovery.ResolveHid(iface.HandleKey), iface, endpoint.Name);
        if (feature) return await FeatureAsync(handle, request, ct).ConfigureAwait(false);
        await using var stream = new FileStream(handle, FileAccess.ReadWrite, 1, isAsync: true);
        var data = new byte[request.ReplyLength];
        try
        {
            await stream.WriteAsync(request.Payload, ct).ConfigureAwait(false);
            // Ignore unrelated vendor packets within one deadline, never log their contents.
            for (var n = 0; n < 16; n++)
            {
                var count = await stream.ReadAsync(data, ct).ConfigureAwait(false);
                if (count == 0) throw new DeviceException(Failure.Disconnected);
                if (count != data.Length) throw new DeviceException(Failure.InvalidReport);
                if (request.IsReply(data)) return data;
            }
            throw new DeviceException(Failure.InvalidReport);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Timeout);
        }
    }

    [LibraryImport("hid.dll", SetLastError = true)]
    private static unsafe partial byte HidD_SetFeature(SafeFileHandle handle, byte* report, int length);
    [LibraryImport("hid.dll", SetLastError = true)]
    private static unsafe partial byte HidD_GetFeature(SafeFileHandle handle, byte* report, int length);
    [LibraryImport("kernel32.dll")]
    private static partial int CancelIoEx(SafeFileHandle handle, nint overlapped);

    private static unsafe void TransferFeature(SafeFileHandle handle, byte[] payload, bool send)
    {
        fixed (byte* buffer = payload)
        {
            var success = send ? HidD_SetFeature(handle, buffer, payload.Length) : HidD_GetFeature(handle, buffer, payload.Length);
            if (success == 0) throw new DeviceException(NativeFailure(Marshal.GetLastPInvokeError()));
        }
    }

    private static async Task<ReadOnlyMemory<byte>> FeatureAsync(SafeFileHandle handle, StatusRequest request, CancellationToken token)
    {
        using var cancel = token.Register(() => CancelIoEx(handle, 0));
        token.ThrowIfCancellationRequested();
        // Only the catalogue's read-status request is written to the feature mailbox.
        TransferFeature(handle, request.Payload, send: true);
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), token).ConfigureAwait(false);
            byte[] reply = new byte[request.ReplyLength];
            reply[0] = request.Payload[0];
            TransferFeature(handle, reply, send: false);
            if (request.IsReply(reply)) return reply;
        }
        throw new DeviceException(Failure.Timeout);
    }

    private static Failure NativeFailure(int error) => error switch
    {
        5 => Failure.AccessDenied, 32 or 33 or 170 => Failure.Busy,
        2 or 3 or 6 or 1167 => Failure.Disconnected, 995 or 121 or 1460 => Failure.Timeout,
        _ => Failure.SystemError
    };

    private static SafeFileHandle OpenChecked(string path, HidInterface expected, string product)
    {
        const uint access = 0xC0000000, sharedReadWrite = 3, openExisting = 3, overlapped = 0x40000000;
        var handle = NativeDevices.Open(path, access, sharedReadWrite, 0, openExisting, overlapped, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new DeviceException(NativeFailure(error));
        }
        try
        {
            NativeDevices.Attributes attr = new() { Size = Marshal.SizeOf<NativeDevices.Attributes>() };
            if (NativeDevices.HidD_GetAttributes(handle, ref attr) == 0 ||
                attr.Vid != expected.Vid || attr.Pid != expected.Pid || attr.Revision != expected.Revision ||
                !string.Equals(NativeDevices.Product(handle), product, StringComparison.OrdinalIgnoreCase) ||
                !NativeDevices.TryCaps(handle, out var caps) || caps.Page != expected.Page || caps.Usage != expected.Usage ||
                caps.Input != expected.InputLength || caps.Output != expected.OutputLength || caps.Feature != expected.FeatureLength)
                throw new DeviceException(Failure.Disconnected);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
}
