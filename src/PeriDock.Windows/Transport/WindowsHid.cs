using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid(WindowsDiscovery discovery) : IStatusTransport, IStandardBatteryReader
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
        var iface = target.PortFor(query);
        bool safeCollection = iface.Page >= 0xff00 ||
            (target.Protocol == HidProtocol.NuPhy &&
                iface is { Vid: 0x19F5, Page: 1, Usage: 0, Pid: 0xA011, Interface: 1 }) ||
            (target.Protocol == HidProtocol.MchoseGlw && target.Link == LinkKind.Cable &&
                iface is { Vid: 0x3837, Pid: 0x2015, Interface: 1, Page: 1, Usage: 0,
                    InputLength: 65, OutputLength: 65, FeatureLength: 0 });
        if (!safeCollection || !Fits(iface, request)) throw new DeviceException(Failure.Unsupported);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        int timeout = target.Protocol switch
        {
            HidProtocol.VgnBoard => 2500,
            HidProtocol.AtkN9 or HidProtocol.MHub or HidProtocol.MchoseV9 or HidProtocol.MchoseMc or
                HidProtocol.BragiAudio or HidProtocol.CounterBoard or HidProtocol.RogAudio => 1200,
            HidProtocol.CherryBoard2 => 1500,
            _ when request.Exchange == HidExchange.Listen => 4400,
            _ when request.FollowUp != null => 2400,
            _ => 800
        };
        deadline.CancelAfter(TimeSpan.FromMilliseconds(timeout));
        var ct = deadline.Token;
        bool listen = request.Exchange == HidExchange.Listen && request.FollowUp == null;
        var path = discovery.ResolveHid(iface.HandleKey);
        if (!MatchesFeaturePath(path, iface)) throw new DeviceException(Failure.Unsupported);
        using var handle = OpenChecked(path, iface, endpoint.Name, readOnly: listen, metadataOnly: request.FeatureLayout.HasValue,
            expectedStatusReport: request.ExpectedReport, reports: target.Reports);
        if (request.FeatureLayout is { } required && !NativeDevices.HasFeatureLayout(handle, required))
            throw new DeviceException(Failure.Unsupported);
        ct.ThrowIfCancellationRequested();
        void CheckWatch()
        {
            if (target.RequiresPreview && !discovery.HidWatchReady)
                throw new DeviceException(Failure.PreviewDisabled);
        }

        try
        {
            ReadOnlyMemory<byte> reply;
            if (request.Exchange == HidExchange.Feature)
            {
                using var cancel = ct.Register(() => CancelIoEx(handle, 0));
                reply = await TransferFeatureAsync(iface, request, (data, send) => TransferFeature(handle, data, send),
                    CheckWatch, ct).ConfigureAwait(false);
            }
            else
            {
                CheckWatch();
                await using var stream = new FileStream(handle, listen ? FileAccess.Read : FileAccess.ReadWrite, 1, isAsync: true);
                reply = await TransferAsync(stream, iface, request, CheckWatch, ct, target.Reports).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            CheckWatch();
            return reply;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Timeout);
        }
    }

    internal static bool MatchesFeaturePath(string path, HidInterface port) =>
        port is not { Vid: 0x1915, Pid: 0xae11 or 0xae1c, Page: 0xffa0, Usage: 1 } ||
        path.StartsWith($@"\\?\hid#vid_1915&pid_{port.Pid:x4}&mi_01&col04#", StringComparison.OrdinalIgnoreCase);

    internal static bool Fits(HidInterface iface, StatusRequest request) => request.ReplyLength > 0 &&
        (request.ExpectedReport is not byte id || request.Payload.Length > 0 && request.Payload[0] == id) &&
        request.Exchange switch
        {
            HidExchange.Feature when request.FeatureLayout is { } feature =>
                feature.Fits(iface.FeatureLength) && request.Payload.Length == feature.Length &&
                request.ReplyLength == feature.Length && request.Payload[0] == feature.Id,
            HidExchange.Feature => request.Payload.Length == iface.FeatureLength && request.ReplyLength == iface.FeatureLength,
            HidExchange.Listen => request.Payload.Length == 0 && request.ReplyLength == iface.InputLength,
            HidExchange.Output or HidExchange.SetOutput => request.Payload.Length > 0 &&
                request.Payload.Length == iface.OutputLength && request.ReplyLength == iface.InputLength,
            _ => false
        };

    // One deadline, mutex, handle and consent window for the entire transaction. A model ACK
    // from a previous poll is never sufficient to trigger a second request.
    internal static async Task<ReadOnlyMemory<byte>> TransferAsync(Stream stream, HidInterface iface,
        StatusRequest request, Action checkWatch, CancellationToken ct, StatusReportPair? reports = null)
    {
        int limit = request.ExchangeLimit;
        if (limit is < 1 or > 3) throw new DeviceException(Failure.Unsupported);
        for (int step = 0; step < limit; step++)
        {
            ct.ThrowIfCancellationRequested();
            checkWatch();
            if (!Fits(iface, request) || request.Exchange == HidExchange.Feature ||
                reports is { } pair && request.Exchange != HidExchange.Listen && request.Payload[0] != pair.Output)
                throw new DeviceException(Failure.Unsupported);
            if (request.Exchange == HidExchange.SetOutput)
            {
                // Never switch between transfer methods as an automatic fallback.
                if (stream is not FileStream file) throw new DeviceException(Failure.Unsupported);
                var handle = file.SafeFileHandle;
                using var cancel = ct.Register(() => CancelIoEx(handle, 0));
                ct.ThrowIfCancellationRequested();
                SetOutput(handle, request.Payload);
            }
            else if (request.Exchange == HidExchange.Output)
                await stream.WriteAsync(request.Payload, ct).ConfigureAwait(false);

            var data = new byte[request.ReplyLength];
            bool matched = false;
            for (var n = 0; n < 16; n++)
            {
                var count = await stream.ReadAsync(data, ct).ConfigureAwait(false);
                if (count == 0) throw new DeviceException(Failure.Disconnected);
                if (count != data.Length) throw new DeviceException(Failure.InvalidReport);
                if (reports is { } ids && data[0] != ids.Input || !request.IsReply(data)) continue;
                matched = true;
                break;
            }
            if (!matched) throw new DeviceException(Failure.InvalidReport);
            ct.ThrowIfCancellationRequested();
            if (request.FollowUp == null) return data;
            request = request.FollowUp(data);
        }
        throw new DeviceException(Failure.InvalidReport);
    }

    [LibraryImport("hid.dll", SetLastError = true)]
    private static unsafe partial byte HidD_SetOutputReport(SafeFileHandle handle, byte* report, int length);

    private static unsafe void SetOutput(SafeFileHandle handle, byte[] data)
    {
        fixed (byte* bytes = data)
            if (HidD_SetOutputReport(handle, bytes, data.Length) == 0)
                throw new DeviceException(NativeFailure(Marshal.GetLastPInvokeError()));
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

    internal static async Task<ReadOnlyMemory<byte>> TransferFeatureAsync(HidInterface port, StatusRequest request,
        Action<byte[], bool> transfer, Action checkWatch, CancellationToken token)
    {
        if (request.Exchange != HidExchange.Feature || !Fits(port, request))
            throw new DeviceException(Failure.Unsupported);
        token.ThrowIfCancellationRequested();
        checkWatch();
        // HidD_*Feature takes the collection's FeatureReportByteLength even
        // when the selected ID is shorter. Only ID 05 and its status payload
        // are copied for a short mailbox. ID 04 is never requested.
        var outgoing = request.Payload;
        if (outgoing.Length < port.FeatureLength)
        {
            outgoing = new byte[port.FeatureLength];
            request.Payload.CopyTo(outgoing, 0);
        }
        transfer(outgoing, true);
        // Never resend the command on an empty reply. Allow a delayed mailbox
        // update using GET_FEATURE only and keep existing legacy timings.
        int reads = request.FeatureLayout.HasValue ? 3 : 6;
        int delay = request.FeatureLayout?.Id == 6 ? 30 : 20;
        ReadOnlyMemory<byte> provisional = default;
        for (var i = 0; i < reads; i++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(delay), token).ConfigureAwait(false);
            checkWatch();
            byte[] reply = new byte[port.FeatureLength];
            reply[0] = request.Payload[0];
            transfer(reply, false);
            token.ThrowIfCancellationRequested();
            var message = reply.AsMemory(0, request.ReplyLength);
            if (!request.IsReply(message)) continue;
            if (request.ProvisionalReply?.Invoke(message) != true) return message;
            provisional = message;
        }
        if (!provisional.IsEmpty) return provisional;
        throw new DeviceException(Failure.Timeout);
    }

    private static Failure NativeFailure(int error) => error switch
    {
        5 => Failure.AccessDenied, 32 or 33 or 170 => Failure.Busy,
        2 or 3 or 6 or 1167 => Failure.Disconnected, 995 or 121 or 1460 => Failure.Timeout,
        _ => Failure.SystemError
    };

    public unsafe BatteryFeatureSample ReadBattery(Endpoint endpoint, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!endpoint.StandardBatteryPreview || !endpoint.PreviewProtocol || !discovery.HidWatchReady)
            throw new DeviceException(Failure.PreviewDisabled);
        if (StandardBatteryAdapter.Select(endpoint) is not { BatteryFeature: { } feature } iface)
            throw new DeviceException(Failure.Unsupported);
        using var lease = Claim(endpoint);
        // As in descriptor enumeration, access mask zero never opens an input stream.
        // A driver refusing this query is not retried with wider access.
        using var handle = OpenChecked(discovery.ResolveHid(iface.HandleKey), iface, endpoint.Name, standardBatteryOnly: true);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(800));
        using var stop = deadline.Token.Register(() => CancelIoEx(handle, 0));
        var report = new byte[iface.FeatureLength];
        report[0] = feature.ReportId;
        deadline.Token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
        fixed (byte* bytes = report)
            if (HidD_GetFeature(handle, bytes, report.Length) == 0)
                throw new DeviceException(NativeFailure(Marshal.GetLastPInvokeError()));
        deadline.Token.ThrowIfCancellationRequested();
        var result = NativeDevices.BatteryValue(handle, feature, report);
        deadline.Token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled);
        return result;
    }

    internal static bool ProductMatches(HidInterface expected, string label, string? observed, bool standardBatteryOnly,
        (string? Name, string? Container) bus = default) =>
        standardBatteryOnly && expected.BatteryFeature != null && expected.BatteryProductKey is { } key
            ? HidInventory.FeatureProductKey(observed, bus) == key
            : string.Equals(observed, label, StringComparison.OrdinalIgnoreCase);

    private static bool CheckProduct(SafeFileHandle handle, string path, HidInterface expected, string label,
        bool standardBatteryOnly)
    {
        var observed = NativeDevices.Product(handle);
        var bus = standardBatteryOnly && expected.BatteryProductKey != null && string.IsNullOrWhiteSpace(observed)
            ? NativeDevices.CurrentBusProduct(path) : default;
        return ProductMatches(expected, label, observed, standardBatteryOnly, bus);
    }

    private static SafeFileHandle OpenChecked(string path, HidInterface expected, string product,
        bool metadataOnly = false, bool readOnly = false, byte? expectedStatusReport = null,
        StatusReportPair? reports = null, bool standardBatteryOnly = false)
    {
        const uint access = 0xC0000000, read = 0x80000000, sharedReadWrite = 3, openExisting = 3, overlapped = 0x40000000;
        var handle = NativeDevices.Open(path, metadataOnly || standardBatteryOnly ? 0 : readOnly ? read : access,
            sharedReadWrite, 0, openExisting, overlapped, 0);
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
                !CheckProduct(handle, path, expected, product, standardBatteryOnly) ||
                !NativeDevices.TryCaps(handle, out var caps, out var feature, expectedStatusReport, reports) ||
                feature != expected.BatteryFeature ||
                caps.Page != expected.Page || caps.Usage != expected.Usage ||
                caps.Input != expected.InputLength || caps.Output != expected.OutputLength || caps.Feature != expected.FeatureLength)
                throw new DeviceException(Failure.Disconnected);
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
}
