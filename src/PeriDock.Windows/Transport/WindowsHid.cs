using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed class WindowsHid(WindowsDiscovery discovery) : IStatusTransport
{
    public async Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var target = HidCatalog.Match(endpoint) ?? throw new DeviceException(Failure.Unsupported);
        var request = HidCatalog.Request(target, query);
        var iface = target.Collection;
        if (request.Exchange != HidExchange.Output || request.Payload.Length != iface.OutputLength ||
            request.ReplyLength != iface.InputLength || iface.Page < 0xff00)
            throw new DeviceException(Failure.Unsupported);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(800));
        var ct = deadline.Token;
        using var handle = OpenChecked(discovery.ResolveHid(iface.HandleKey), iface);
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

    private static SafeFileHandle OpenChecked(string path, HidInterface expected)
    {
        const uint access = 0xC0000000, sharedReadWrite = 3, openExisting = 3, overlapped = 0x40000000;
        var handle = NativeDevices.Open(path, access, sharedReadWrite, 0, openExisting, overlapped, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new DeviceException(error switch
            {
                5 => Failure.AccessDenied, 32 or 33 or 170 => Failure.Busy,
                2 or 3 or 6 or 1167 => Failure.Disconnected, _ => Failure.SystemError
            });
        }
        try
        {
            NativeDevices.Attributes attr = new() { Size = Marshal.SizeOf<NativeDevices.Attributes>() };
            if (NativeDevices.HidD_GetAttributes(handle, ref attr) == 0 ||
                attr.Vid != expected.Vid || attr.Pid != expected.Pid || attr.Revision != expected.Revision ||
                !NativeDevices.TryCaps(handle, out var caps) || caps.Page != expected.Page || caps.Usage != expected.Usage ||
                caps.Input != expected.InputLength || caps.Output != expected.OutputLength || caps.Feature != expected.FeatureLength)
                throw new DeviceException(Failure.Disconnected);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
}
