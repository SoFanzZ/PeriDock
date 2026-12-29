using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid(WindowsDiscovery discovery, HidTraffic? traffic = null) : IStatusTransport, IStandardBatteryReader
{
    // The desktop and standalone probe can run concurrently. Creation is atomic and the last handle
    // closes the lease even after a crash. No thread owns the mutex across an await.
    public IDisposable Claim(Endpoint endpoint)
    {
        var name = @"Local\PeriDock.Hid." + DeviceNames.Key(endpoint.BusId);
        var lease = new Mutex(initiallyOwned: false, name, out var created);
        if (created) return lease;
        lease.Dispose();
        throw new DeviceException(Failure.Busy) { Stage = ReadStage.Open };
    }

    public async Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var target = HidCatalog.Match(endpoint) ?? throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.Selection };
        if (target.PushOnly || endpoint.ListenOnly && !HidCatalog.IsListenOnly(target.Protocol))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.Selection };
        if (target.RequiresPreview && (!endpoint.PreviewProtocol || !discovery.HidWatchReady))
            throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        var request = HidCatalog.Request(target, query);
        if (target.FamilyMatch && !target.AutoReadCandidate)
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.Selection };
        if (endpoint.AutomaticRead)
        {
            bool single = target.FamilyMatch || target.InputQuery || target.Link == LinkKind.Cable ||
                target.Protocol == HidProtocol.DriverCore;
            if (!target.AutoReadCandidate || single && (query != StatusQuery.Battery || request.FollowUp != null))
                throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
            GuardAutomaticAccess(endpoint, target.Protocol);
        }
        else if (!target.RequiresPreview || target.Protocol is HidProtocol.QuantumLegacy or
            HidProtocol.CloudAlpha or HidProtocol.CloudFlight or HidProtocol.CloudAlpha2)
            // Protect the verified ATK paths and the legacy headset trials too.
            GuardMailbox(target.Protocol, target.Collection);
        var iface = target.PortFor(query);
        bool safeCollection = iface.Page >= 0xff00 ||
            target.Protocol == HidProtocol.QuantumLegacy && QuantumLegacy.Fits(iface, request) ||
            target.Protocol == HidProtocol.Telink && TelinkStatus.Fits(iface, request) ||
            (target.Protocol == HidProtocol.NuPhy &&
                iface is { Vid: 0x19F5, Page: 1, Usage: 0, Pid: 0xA011, Interface: 1 }) ||
            (target.Protocol == HidProtocol.MchoseGlw && target.Link == LinkKind.Cable &&
                iface is { Vid: 0x3837, Pid: 0x2015, Interface: 1, Page: 1, Usage: 0,
                    InputLength: 65, OutputLength: 65, FeatureLength: 0 });
        if (!safeCollection || !Fits(iface, request))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        int timeout = target.Protocol switch
        {
            HidProtocol.VgnBoard => 2500,
            HidProtocol.AtkN9 or HidProtocol.MHub or HidProtocol.MchoseV9 or HidProtocol.MchoseMc or
                HidProtocol.BragiAudio or HidProtocol.CounterBoard or HidProtocol.RogAudio => 1200,
            HidProtocol.CherryBoard2 => 1500,
            _ when request.FinalFeatureDelayMs is int last && request.FeatureReadIntervalMs is int interval
                => 2 * interval + last + 550,
            _ when request.Exchange == HidExchange.Listen => 4400,
            _ when request.FollowUp != null => 2400,
            _ => 800
        };
        deadline.CancelAfter(TimeSpan.FromMilliseconds(timeout));
        var ct = deadline.Token;
        bool listen = request.Exchange == HidExchange.Listen && request.FollowUp == null;
        var path = ResolvePath(iface);
        if (!MatchesFeaturePath(path, iface) || !MatchesCableStatusPath(path, iface))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.InterfacePath };
        if (target is { AutomaticRead: true, Protocol: HidProtocol.NuPhy } &&
            !path.StartsWith(@"\\?\hid#vid_19f5&pid_a011&mi_01#", StringComparison.OrdinalIgnoreCase))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.InterfacePath };
        using var handle = OpenChecked(path, iface, endpoint.Name, readOnly: listen,
            metadataOnly: request.Exchange == HidExchange.ReadFeatures ||
                request.Exchange == HidExchange.Feature && request.FeatureLayout.HasValue,
            expectedStatusReport: RequiredReport(target, request),
            reports: target.Protocol == HidProtocol.NuPhy && !target.AutomaticRead ? null : target.Reports);
        if (request.FeatureLayout is { } required && !NativeDevices.HasFeatureLayout(handle, required,
            MatchesSoraMinimumFingerprint(endpoint, iface, path, request), target.Protocol))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        ct.ThrowIfCancellationRequested();
        void CheckWatch()
        {
            if (target.RequiresPreview && !discovery.HidWatchReady)
                throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        }

        try
        {
            ReadOnlyMemory<byte> reply;
            if (request.Exchange == HidExchange.ReadFeatures)
            {
                if (target.Protocol != HidProtocol.QuantumLegacy ||
                    !NativeDevices.HasQuantumReports(handle, iface.FeatureLength))
                    throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
                using var cancel = ct.Register(() => CancelIoEx(handle, 0));
                reply = ReadQuantumFeatures(iface, request, data => TransferFeature(handle, data, false, traffic), CheckWatch, ct);
            }
            else if (request.Exchange == HidExchange.Feature)
            {
                using var cancel = ct.Register(() => CancelIoEx(handle, 0));
                reply = await TransferFeatureAsync(iface, request, (data, send) => TransferFeature(handle, data, send, traffic),
                    CheckWatch, ct).ConfigureAwait(false);
            }
            else
            {
                CheckWatch();
                await using var stream = new FileStream(handle, listen ? FileAccess.Read : FileAccess.ReadWrite, 1, isAsync: true);
                reply = await TransferAsync(stream, iface, request, CheckWatch, ct, target.Reports, traffic: traffic).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            CheckWatch();
            return reply;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Timeout) { Stage = ReadStage.Receive };
        }
    }

    private string ResolvePath(HidInterface port)
    {
        try { return discovery.ResolveHid(port.HandleKey); }
        catch (DeviceException ex) { throw new DeviceException(ex.Reason) { Stage = ReadStage.InterfacePath }; }
    }

    internal static bool MatchesFeaturePath(string path, HidInterface port)
    {
        if (QuantumLegacy.Compatible(port) ||
            port is { Page: 0xffff, Usage: 0 } or { Vid: 0x3973, Page: 0xffa0, Usage: 2 } &&
            DriverCore.Profiles.Any(p => p.Vid == port.Vid && p.Pid == port.Pid))
        {
            string expected = $@"\\?\hid#vid_{port.Vid:x4}&pid_{port.Pid:x4}&mi_{port.Interface:x2}";
            if (port.Interface is < 0 or > 255 || !path.StartsWith(expected, StringComparison.OrdinalIgnoreCase)) return false;
            var suffix = path.AsSpan(expected.Length);
            return suffix.Length > 1 && suffix[0] == '#' ||
                suffix.Length > 7 && suffix.StartsWith("&col", StringComparison.OrdinalIgnoreCase) &&
                char.IsAsciiHexDigit(suffix[4]) && char.IsAsciiHexDigit(suffix[5]) &&
                (suffix[4] != '0' || suffix[5] != '0') && suffix[6] == '#';
        }
        if (port is not { Vid: 0x1915, Pid: 0xae11 or 0xae1c or 0xac11 or 0xac12 or 0xac13,
            Page: 0xffa0, Usage: 1 }) return true;
        // ColXX is an ordinal, not the function of the collection. The unique
        // vendor-only mailbox and both report lengths must still match on the
        // handle. Never accept a different physical interface or a path alias.
        if (port is not { Interface: 1, InputLength: 0, OutputLength: 0, FeatureLength: 704 }) return false;
        string portPath = $@"\\?\hid#vid_1915&pid_{port.Pid:x4}&mi_01";
        if (port.Pid is 0xac11 or 0xac12 or 0xac13 && path.StartsWith(portPath + "#", StringComparison.OrdinalIgnoreCase))
            return path.Length > portPath.Length + 1;
        string prefix = portPath + "&col";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var tail = path.AsSpan(prefix.Length);
        return tail.Length > 3 && tail[2] == '#' && char.IsAsciiHexDigit(tail[0]) && char.IsAsciiHexDigit(tail[1]) &&
            (tail[0] != '0' || tail[1] != '0');
    }

    internal static bool MatchesCableStatusPath(string path, HidInterface port)
    {
        if (port is { Vid: 0x3837, Pid: 0x4031 })
            return port is { Interface: 2, CollectionNumber: 2, DedicatedReport: 0x4d } &&
                HidInventory.MchoseCollection(path) == 2;
        if (port is not { Vid: 0x2dc8, Pid: 0x2028 }) return true;
        const string prefix = @"\\?\hid#vid_2dc8&pid_2028&mi_02";
        if (port.Interface != 2 || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var tail = path.AsSpan(prefix.Length);
        return tail.Length > 1 && tail[0] == '#' ||
            tail.Length > 7 && tail.StartsWith("&col", StringComparison.OrdinalIgnoreCase) &&
            char.IsAsciiHexDigit(tail[4]) && char.IsAsciiHexDigit(tail[5]) && tail[6] == '#' &&
            (tail[4] != '0' || tail[5] != '0');
    }

    // MyFinder #2904: two revisions expose only data-bit minima for BOTH
    // features on Windows. The exception is tied to their entire five-
    // collection footprint. Inspect sibling metadata only, never their input.
    internal static bool MatchesSoraMinimumFingerprint(Endpoint endpoint, HidInterface port, string path,
        StatusRequest request)
    {
        if (port is not { Vid: 0x1915, Interface: 1, Page: 0xffa0, Usage: 1, InputLength: 0, OutputLength: 0,
                FeatureLength: 704 } ||
            (port.Pid, port.Revision, endpoint.Link, endpoint.Key.Slot) is not
                ((0xae1c, 0x0200, LinkKind.Receiver, 1) or (0xae11, 0x0100, LinkKind.Cable, null)) ||
            endpoint is not { Kind: DeviceKind.Mouse, ContainerHint.Length: 32,
                Interfaces: { Count: 5 } all, UsbMatch: UsbMatch.Preview, PreviewProtocol: true, Key.Child: null,
                ReceiverSlots: 0, BatteryProtocol: nameof(HidProtocol.NinjaStatus) } ||
            !path.StartsWith($@"\\?\hid#vid_1915&pid_{port.Pid:x4}&mi_01&col04#", StringComparison.OrdinalIgnoreCase) ||
            request is not { Exchange: HidExchange.Feature, FeatureLayout: { Id: 5, Length: 32, OtherId: 4, OtherLength: 704 },
                Payload.Length: 32, ReplyLength: 32, FollowUp: null } ||
            request.Payload is not [5, 0x15, 0, 0, 1, ..] ||
            request.Payload.AsSpan(5).ContainsAnyExcept((byte)0)) return false;

        return NinjaForce.HasDualPointerLayout(port, all) &&
            HidCatalog.Match(endpoint) is { Protocol: HidProtocol.NinjaStatus, Model: "Ninjutso Sora V2" } target &&
            target.Collection == port;
    }

    // A shared collection can expose the same pair of IDs as the dedicated
    // one in the inventory. Check exclusivity again on the handle we use.
    internal static byte? RequiredReport(HidTarget target, StatusRequest request) =>
        target.AutomaticRead && target.Reports is { } pair && pair.Output == pair.Input
            ? pair.Input
            : request.ExpectedReport ?? (target.AutoReadCandidate &&
                request.Exchange == HidExchange.Listen && request.FollowUp != null ? target.Collection.DedicatedReport : null);

    internal static bool Fits(HidInterface iface, StatusRequest request) => request.ReplyLength > 0 &&
        (request.ExpectedReport is not byte id || request.Payload.Length > 0 && request.Payload[0] == id) &&
        request.Exchange switch
        {
            HidExchange.ReadFeatures => QuantumLegacy.Fits(iface, request),
            HidExchange.FeatureInput => QuantumStatus.Fits(iface, request) ||
                iface is { Page: 0xff10, Usage: 1, InputLength: 65, OutputLength: 65, FeatureLength: 9 } &&
                request.FeatureLayout == new FeatureReportLayout(0, 9) && request.ReplyLength == 65 &&
                request.Payload is [0, 0x82, 0, 0, 0, 0, 0, 0, 0] && request.FollowUp == null,
            HidExchange.Feature when iface.Page == 0x008c => TelinkStatus.Fits(iface, request),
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
        StatusRequest request, Action checkWatch, CancellationToken ct, StatusReportPair? reports = null,
        Action<byte[]>? featureWriter = null, HidTraffic? traffic = null)
    {
        int limit = request.ExchangeLimit;
        if (limit is < 1 or > 3) throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        for (int step = 0; step < limit; step++)
        {
            ct.ThrowIfCancellationRequested();
            checkWatch();
            if (!Fits(iface, request) || request.Exchange is HidExchange.Feature or HidExchange.ReadFeatures ||
                reports is { } pair && request.Exchange != HidExchange.Listen && request.Payload[0] != pair.Output &&
                !(pair == QuantumStatus.Reports && QuantumStatus.Fits(iface, request)))
                throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
            if (request.Exchange == HidExchange.FeatureInput)
            {
                if (featureWriter != null) featureWriter(request.Payload);
                else if (stream is FileStream file)
                {
                    var handle = file.SafeFileHandle;
                    using var cancel = ct.Register(() => CancelIoEx(handle, 0));
                    ct.ThrowIfCancellationRequested();
                    TransferFeature(handle, request.Payload, true, traffic);
                }
                else throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.Send };
            }
            else if (request.Exchange == HidExchange.SetOutput)
            {
                // Never switch between transfer methods as an automatic fallback.
                if (stream is not FileStream file)
                    throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.Send };
                var handle = file.SafeFileHandle;
                using var cancel = ct.Register(() => CancelIoEx(handle, 0));
                ct.ThrowIfCancellationRequested();
                traffic?.Output();
                SetOutput(handle, request.Payload);
            }
            else if (request.Exchange == HidExchange.Output)
            {
                traffic?.Output();
                try { await stream.WriteAsync(request.Payload, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
                {
                    throw new DeviceException(DeviceErrors.From(ex)) { Stage = ReadStage.Send };
                }
            }

            var data = new byte[request.ReplyLength];
            bool matched = false, echoOnly = true;
            bool truncated = false;
            for (var n = 0; n < 16; n++)
            {
                int count;
                try { count = await stream.ReadAsync(data, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
                {
                    throw new DeviceException(DeviceErrors.From(ex)) { Stage = ReadStage.Receive };
                }
                if (count == 0) throw new DeviceException(Failure.Disconnected) { Stage = ReadStage.Receive };
                if (count != data.Length)
                {
                    // An isolated short interrupt read may precede a complete status report.
                    // Discard it entirely. Do not repeat the command or extend the deadline.
                    if (truncated || request.Exchange != HidExchange.Output)
                        throw new DeviceException(Failure.InvalidReport) { Stage = ReadStage.Receive };
                    truncated = true;
                    echoOnly = false;
                    continue;
                }
                if (reports is { } ids && data[0] != ids.Input || !request.IsReply(data))
                {
                    echoOnly &= data.AsSpan().SequenceEqual(request.Payload);
                    continue;
                }
                matched = true;
                break;
            }
            if (!matched) throw new DeviceException(Failure.InvalidReport)
                { Stage = echoOnly ? ReadStage.Echo : ReadStage.Decode };
            ct.ThrowIfCancellationRequested();
            if (request.FollowUp == null) return data;
            try { request = request.FollowUp(data); }
            catch (DeviceException ex) when (ex.Stage == ReadStage.Unknown)
            {
                throw new DeviceException(ex.Reason) { Stage = ReadStage.Decode };
            }
        }
        throw new DeviceException(Failure.InvalidReport) { Stage = ReadStage.Decode };
    }

    [LibraryImport("hid.dll", SetLastError = true)]
    private static unsafe partial byte HidD_SetOutputReport(SafeFileHandle handle, byte* report, int length);

    private static unsafe void SetOutput(SafeFileHandle handle, byte[] data)
    {
        fixed (byte* bytes = data)
            if (HidD_SetOutputReport(handle, bytes, data.Length) == 0)
                throw new DeviceException(NativeFailure(Marshal.GetLastPInvokeError())) { Stage = ReadStage.Send };
    }

    [LibraryImport("hid.dll", SetLastError = true)]
    private static unsafe partial byte HidD_SetFeature(SafeFileHandle handle, byte* report, int length);
    [LibraryImport("hid.dll", SetLastError = true)]
    private static unsafe partial byte HidD_GetFeature(SafeFileHandle handle, byte* report, int length);
    [LibraryImport("kernel32.dll")]
    private static partial int CancelIoEx(SafeFileHandle handle, nint overlapped);

    private static unsafe void TransferFeature(SafeFileHandle handle, byte[] payload, bool send, HidTraffic? traffic)
    {
        if (send) traffic?.Output(); else traffic?.Get();
        fixed (byte* buffer = payload)
        {
            var success = send ? HidD_SetFeature(handle, buffer, payload.Length) : HidD_GetFeature(handle, buffer, payload.Length);
            if (success == 0) throw new DeviceException(NativeFailure(Marshal.GetLastPInvokeError()))
                { Stage = send ? ReadStage.Send : ReadStage.Receive };
        }
    }

    internal static ReadOnlyMemory<byte> ReadQuantumFeatures(HidInterface port, StatusRequest request,
        Action<byte[]> get, Action checkWatch, CancellationToken token)
    {
        if (!QuantumLegacy.Fits(port, request))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        byte Read(byte id)
        {
            token.ThrowIfCancellationRequested();
            checkWatch();
            var data = new byte[port.FeatureLength];
            data[0] = id;
            data[1] = 0xff; // a successful call that left the buffer untouched is not zero
            get(data);
            token.ThrowIfCancellationRequested();
            if (data[0] != id || data[1] == 0xff)
                throw new DeviceException(Failure.InvalidReport) { Stage = ReadStage.Receive };
            return data[1];
        }
        var link = Read(QuantumLegacy.Link);
        if (link != 1) throw new DeviceException(link == 0 ? Failure.Disconnected : Failure.InvalidReport)
            { Stage = ReadStage.Receive };
        byte[] response = [QuantumLegacy.Level, Read(QuantumLegacy.Level)];
        if (!request.IsReply(response)) throw new DeviceException(Failure.InvalidReport) { Stage = ReadStage.Decode };
        return response;
    }

    internal static async Task<ReadOnlyMemory<byte>> TransferFeatureAsync(HidInterface port, StatusRequest request,
        Action<byte[], bool> transfer, Action checkWatch, CancellationToken token)
    {
        if (request.Exchange != HidExchange.Feature || !Fits(port, request))
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        token.ThrowIfCancellationRequested();
        checkWatch();
        // HidD_*Feature takes the collection's FeatureReportByteLength even
        // when the selected ID is shorter. Only ID 05 and its status payload
        // are copied for a short mailbox. ID 04 is never requested.
        // Telink's separate 51 mailbox uses 21 bytes in both directions,
        // never the 1001-byte length belonging to a different report ID.
        int transferBytes = TelinkStatus.Fits(port, request) ? 21 : port.FeatureLength;
        var outgoing = request.Payload;
        if (outgoing.Length < transferBytes)
        {
            outgoing = new byte[transferBytes];
            request.Payload.CopyTo(outgoing, 0);
        }
        transfer(outgoing, true);
        // Never resend a command on an empty reply. Read the 05/15 mailbox
        // after it has settled (AE1C, Wireless Battery #252). A delayed
        // reply still has two GET attempts without another SET or wake-up.
        int reads = request.FeatureLayout.HasValue ? 3 : 6;
        int delay = request.FeatureReadIntervalMs ?? (request.FeatureLayout?.Id == 6 ? 30 : 20);
        bool status = request.FeatureLayout is { Id: 5, Length: 32, OtherId: 4 } && request.Payload[1] == 0x15;
        int firstDelay = request.FeatureReadIntervalMs ?? (status ? 90 : request.FeatureLayout?.Id == 0 ? 60 : delay);
        bool echoOnly = true;
        ReadOnlyMemory<byte> provisional = default;
        for (var i = 0; i < reads; i++)
        {
            int wait = i == 0 ? firstDelay : i == reads - 1 ? request.FinalFeatureDelayMs ?? delay : delay;
            await Task.Delay(TimeSpan.FromMilliseconds(wait), token).ConfigureAwait(false);
            checkWatch();
            token.ThrowIfCancellationRequested();
            byte[] reply = new byte[transferBytes];
            reply[0] = request.Payload[0];
            transfer(reply, false);
            token.ThrowIfCancellationRequested();
            var message = reply.AsMemory(0, request.ReplyLength);
            if (!request.IsReply(message))
            {
                echoOnly &= message.Span.SequenceEqual(request.Payload);
                continue;
            }
            if (request.ProvisionalReply?.Invoke(message) != true) return message;
            provisional = message;
        }
        if (!provisional.IsEmpty) return provisional;
        throw new DeviceException(Failure.Timeout) { Stage = echoOnly ? ReadStage.Echo : ReadStage.Receive };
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
            throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        if (StandardBatteryAdapter.Select(endpoint) is not { BatteryFeature: { InputOnly: false } feature } iface)
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        using var lease = Claim(endpoint);
        // As in descriptor enumeration, access mask zero never opens an input stream.
        // A driver refusing this query is not retried with wider access.
        using var handle = OpenChecked(ResolvePath(iface), iface, endpoint.Name, standardBatteryOnly: true);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(800));
        using var stop = deadline.Token.Register(() => CancelIoEx(handle, 0));
        var report = new byte[iface.FeatureLength];
        report[0] = feature.ReportId;
        deadline.Token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        traffic?.Get();
        fixed (byte* bytes = report)
            if (HidD_GetFeature(handle, bytes, report.Length) == 0)
                throw new DeviceException(NativeFailure(Marshal.GetLastPInvokeError())) { Stage = ReadStage.Receive };
        deadline.Token.ThrowIfCancellationRequested();
        BatteryFeatureSample result;
        try { result = NativeDevices.BatteryValue(handle, feature, report); }
        catch (DeviceException ex) when (ex.Stage == ReadStage.Unknown)
        {
            throw new DeviceException(ex.Reason) { Stage = ReadStage.Decode };
        }
        deadline.Token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        return result;
    }

    internal static bool ProductMatches(HidInterface expected, string label, string? observed, bool standardBatteryOnly,
        (string? Name, string? Container) bus = default) =>
        !standardBatteryOnly && expected.StatusBusKey is { } statusKey
            ? HidInventory.StatusProductKey(observed, bus) == statusKey &&
                bus.Name.AsSpan().Trim().Equals(label, StringComparison.OrdinalIgnoreCase)
        : standardBatteryOnly && expected.BatteryFeature != null && expected.BatteryProductKey is { } key
            ? HidInventory.FeatureProductKey(observed, bus) == key
            : string.Equals(observed, label, StringComparison.OrdinalIgnoreCase);

    private static bool CheckProduct(SafeFileHandle handle, string path, HidInterface expected, string label,
        bool standardBatteryOnly, bool readOnly)
    {
        var observed = NativeDevices.Product(handle);
        if (readOnly && !standardBatteryOnly && label == "Rapoo MT760" &&
            Rapoo.Mt760Status(expected) && string.IsNullOrWhiteSpace(observed)) return true;
        var bus = (standardBatteryOnly ? expected.BatteryProductKey != null && string.IsNullOrWhiteSpace(observed)
                                       : expected.StatusBusKey != null)
            ? NativeDevices.CurrentBusProduct(path) : default;
        return ProductMatches(expected, label, observed, standardBatteryOnly, bus);
    }

    private static SafeFileHandle OpenChecked(string path, HidInterface expected, string product,
        bool metadataOnly = false, bool readOnly = false, byte? expectedStatusReport = null,
        StatusReportPair? reports = null, bool standardBatteryOnly = false)
    {
        const uint access = 0xC0000000, read = 0x80000000, sharedReadWrite = 3, openExisting = 3, overlapped = 0x40000000;
        bool batteryMetadata = standardBatteryOnly && !(readOnly && expected.BatteryFeature?.InputOnly == true);
        var handle = NativeDevices.Open(path, metadataOnly || batteryMetadata ? 0 : readOnly ? read : access,
            sharedReadWrite, 0, openExisting, overlapped, 0);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new DeviceException(NativeFailure(error)) { Stage = ReadStage.Open };
        }
        try
        {
            NativeDevices.Attributes attr = new() { Size = Marshal.SizeOf<NativeDevices.Attributes>() };
            if (NativeDevices.HidD_GetAttributes(handle, ref attr) == 0 ||
                attr.Vid != expected.Vid || attr.Pid != expected.Pid || attr.Revision != expected.Revision ||
                !CheckProduct(handle, path, expected, product, standardBatteryOnly, readOnly))
                throw new DeviceException(Failure.Disconnected) { Stage = ReadStage.Open };
            bool wh80 = attr is { Vid: 0x19f5, Pid: 0xa011, Revision: 0x0116 } && expectedStatusReport == 0 &&
                reports == new StatusReportPair(0, 0) && expected.DedicatedReport == 0;
            if (!NativeDevices.TryCaps(handle, out var caps, out var feature, wh80 ? null : expectedStatusReport, wh80 ? null : reports,
                    reports.HasValue ? expected.DirectionalReports : null, hidPlus: attr.Vid == 0x046d,
                    expectedShared: reports.HasValue ? expected.SharedReports : null) ||
                wh80 && (!NativeDevices.Wh80Arrays(attr, expected.Interface, caps) || !NativeDevices.HasWh80Arrays(handle)) ||
                feature != expected.BatteryFeature ||
                expected.UnnumberedFeature && !NativeDevices.HasRazerFeature(handle, caps, attr.Pid,
                    expected.Interface, NativeDevices.PointerReportId(handle, caps)) ||
                caps.Page != expected.Page || caps.Usage != expected.Usage ||
                caps.Input != expected.InputLength || caps.Output != expected.OutputLength || caps.Feature != expected.FeatureLength)
                throw new DeviceException(Failure.Disconnected) { Stage = ReadStage.ReportLayout };
            return handle;
        }
        catch (DeviceException ex) when (ex.Stage == ReadStage.Unknown)
        {
            handle.Dispose();
            throw new DeviceException(ex.Reason) { Stage = ReadStage.ReportLayout };
        }
        catch { handle.Dispose(); throw; }
    }
}
