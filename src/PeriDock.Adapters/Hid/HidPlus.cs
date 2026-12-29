using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal interface IHidPlusTransport
{
    IHidPlusSession OpenHidPlus(Endpoint endpoint);
}

internal interface IHidPlusSession : IAsyncDisposable
{
    Task<ReadOnlyMemory<byte>> ExchangeAsync(HidPlus.Request request, CancellationToken token);
}

// One physical path and slot per session. Only two receiver-local read-only HID++ 1
// registers and HID++ 2 discovery, type, identity and battery getters. No writes
// to pairing registers, feature configuration, device modes or event masks.
internal static partial class HidPlus
{
    internal const Capability BatteryCapabilities =
        Capability.Percent | Capability.Tier | Capability.Voltage | Capability.Charging;
    internal const ushort Unified = 0x1004;
    internal const ushort Standard = 0x1000;
    internal const ushort Voltage = 0x1001;
    internal const ushort Adc = 0x1f20;
    private const ushort Info = 0x0003;
    private const ushort Type = 0x0005;
    private static int sequence;
    // Remember a feature name, never its dynamic index, capabilities, or last
    // value. A new session has a new weak key, including after a USB replug.
    private sealed record FeatureHint(HidInterface Port, HidInterface? Companion, string? Child, ushort Feature);
    private static readonly ConditionalWeakTable<BatterySessionHint, FeatureHint> Preferred = new();

    internal static HidInterface? NotificationPort(Endpoint receiver)
    {
        if (receiver is not { PreviewProtocol: true, UsbMatch: UsbMatch.Preview, PollSensitive: false,
                ListenOnly: false, FixedReceiverRoles: false, Link: LinkKind.Receiver, Key.Slot: >= 1 and <= 6,
                ReceiverSlots: >= 2 and <= 6 } || receiver.Key.Slot > receiver.ReceiverSlots ||
            HidCatalog.Match(receiver) is not { Protocol: HidProtocol.HidPlus, RequiresPreview: true,
                Link: LinkKind.Receiver, Collection: { } first, Companion: { } second } target ||
            target.Slots != receiver.ReceiverSlots || first.Interface != second.Interface ||
            first.HandleKey == second.HandleKey) return null;
        var port = first.InputLength == 7 ? first : second;
        return port is { Vid: 0x046d, Pid: 0xc548 or 0xc52b or 0xc532 or 0xc534,
            Page: 0xff00, Usage: 1, InputLength: 7, OutputLength: 7, FeatureLength: 0 } ? port : null;
    }

    // Short HID++ device connection notification (sub-ID 41). Only interpret
    // the radio link flag. Do not retain the WPID or infer sleep vs power-off.
    internal static ReceiverSlotLink? DecodeLink(ushort product, ReadOnlySpan<byte> frame)
    {
        if (frame.Length != 7 || frame[0] != 0x10 || frame[1] is < 1 or > 6 || frame[2] != 0x41 ||
            (frame[4] & 15) is not (1 or 2) || BinaryPrimitives.ReadUInt16LittleEndian(frame[5..]) is 0 or 0xffff)
            return null;
        bool matches = product switch
        {
            0xc548 => frame[3] == 0x10,
            0xc52b or 0xc532 => frame[3] == 0x04,
            0xc534 => frame[1] <= 2 && frame[3] is 0x03 or 0x06 or 0x0a,
            _ => false
        };
        return matches ? new ReceiverSlotLink(frame[1], (frame[4] & 0x40) == 0) : null;
    }

    internal sealed class Request
    {
        internal ReadOnlyMemory<byte> Data { get; }
        internal bool IsPing => Data.Span[2] == 0 && (Data.Span[3] >> 4) == 1;
        internal bool IsReceiverCheck => Data.Span[2] == 0x83;

        // These are the only two local queries. HID++ 1.0 long-register
        // reads take a short command and return a long response. 0x03 is
        // receiver information and 0x20 describes the first pairing.
        private Request(bool capacity) =>
            Data = new byte[] { 0x10, 0xff, 0x83, 0xb5, capacity ? (byte)3 : (byte)0x20, 0, 0 };
        internal static Request ReceiverCapacity() => new(true);
        internal static Request FirstPairing() => new(false);

        private Request(int length, byte address, byte feature, int function, ushort value, byte nonce)
        {
            if (length is not (7 or 20) || feature > 0x7f ||
                address is not (>= 1 and <= 6 or 0xff))
                throw new DeviceException(Failure.Unsupported);
            var packet = new byte[length];
            packet[0] = (byte)(length == 20 ? 0x11 : 0x10);
            packet[1] = address;
            packet[2] = feature;
            var next = unchecked((uint)Interlocked.Increment(ref sequence));
            packet[3] = (byte)((function << 4) | (int)(1 + next % 15));
            // Some 1.x connection sub-IDs overlap the 2.x feature index space.
            // Keep our reply ID distinct on both the query and observer handles.
            if (feature == 0x41 && function == 0)
            {
                ReadOnlySpan<byte> safeIds = [1, 2, 5, 7, 8, 9, 11, 12, 13, 14, 15];
                packet[3] = safeIds[(int)(next % (uint)safeIds.Length)];
            }
            BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(4), value);
            packet[6] = nonce;
            Data = packet;
        }

        internal static Request Ping(int size, byte address) =>
            new(size, address, 0, 1, 0, (byte)Random.Shared.Next(1, 256));

        internal static Request Discover(int size, byte address, ushort id) =>
            id is Unified or Standard or Voltage or Adc or Info or Type
                ? new(size, address, 0, 0, id, 0) : throw new DeviceException(Failure.Unsupported);

        internal static Request Get(int size, byte address, byte index, ushort id, bool capabilities = false)
        {
            if (index == 0 || capabilities && id is not (Unified or Standard))
                throw new DeviceException(Failure.Unsupported);
            int function = id switch
            {
                Type => 2,
                Unified => capabilities ? 0 : 1,
                Standard => capabilities ? 1 : 0,
                Voltage or Adc or Info => 0,
                _ => throw new DeviceException(Failure.Unsupported)
            };
            return new(size, address, index, function, 0, 0);
        }

        internal bool Matches(ReadOnlySpan<byte> frame)
        {
            if (frame.Length != 7 && frame.Length != 20 || frame[0] != (frame.Length == 7 ? 0x10 : 0x11))
                return false;
            var sent = Data.Span;
            if (frame[1] != sent[1]) return false;
            if (frame[2] is 0xff or 0x8f) return frame[3] == sent[2] && frame[4] == sent[3];
            if (IsReceiverCheck) return frame.Length == 20 && frame[2..5].SequenceEqual(sent[2..5]);
            if (frame[2] != sent[2] || frame[3] != sent[3]) return false;
            // A looped-back root query must never be mistaken for a discovered
            // feature index. A coincidentally identical root reply is ambiguous.
            if (sent[2] == 0 && frame[4..7].SequenceEqual(sent[4..7])) return false;
            // Zero is the notification software ID. Each solicited response must echo
            // our nonzero software ID, and the ping must also echo its challenge byte.
            return !IsPing || frame[6] == sent[6];
        }

        internal void Check(ReadOnlySpan<byte> frame)
        {
            if (!Matches(frame)) throw new DeviceException(Failure.InvalidReport);
            if (frame[2] == 0x8f)
                // A sleeping child and a busy receiver are transient. A
                // receiver resource error alone cannot prove disconnection.
                throw new DeviceException(frame[5] switch
                {
                    0x04 or 0x08 => Failure.Disconnected,
                    0x07 or 0x09 => Failure.Busy,
                    _ => Failure.Unsupported
                });
            if (frame[2] == 0xff)
                throw new DeviceException(frame[5] == 0x08 ? Failure.Busy : Failure.Unsupported);
            if (IsReceiverCheck)
            {
                // Receiver serial numbers are neither needed nor retained.
                // Never fall back to a presumed capacity, slot, or device type.
                if (Data.Span[4] == 3 ? frame[10] != 1 :
                    (frame[11] & 15) != 2 || BinaryPrimitives.ReadUInt16BigEndian(frame[7..]) is 0 or 0xffff)
                    throw new DeviceException(Failure.Unsupported);
            }
            if (IsPing && frame[4] < 2) throw new DeviceException(Failure.Unsupported);
        }
    }

    internal static byte Address(Endpoint endpoint, HidTarget target)
    {
        bool audio = target.Protocol == HidProtocol.HidPlusAudio;
        if (target.Protocol != HidProtocol.HidPlus && !audio || target.Collection.Vid != 0x046d ||
            endpoint.AutomaticRead != target.AutomaticRead ||
            endpoint.AutomaticRead && (audio || !endpoint.AutoReadCandidate || !target.AutoReadCandidate ||
                endpoint.Kind != target.Kind || endpoint.ListenOnly || endpoint.PollSensitive ||
                target.Collection.DedicatedReport != 0x11 || target.Companion?.DedicatedReport != 0x10 ||
                endpoint.Link == LinkKind.Receiver && (!target.RespondingToInput || target.Slots != 1) ||
                endpoint.Link == LinkKind.Cable && endpoint.AutomaticTrigger != AutomaticReadTrigger.Poll) ||
            target.Link != endpoint.Link || target.Slots != endpoint.ReceiverSlots ||
            audio && (target.Kind != DeviceKind.Headset || endpoint.Link != LinkKind.Receiver ||
                endpoint.Key.Slot != 1 || endpoint.Key.Child != null) ||
            !audio && endpoint.Link == LinkKind.Receiver && (endpoint.Key.Slot is not (>= 1 and <= 6) ||
                endpoint.Key.Slot > target.Slots) ||
            endpoint.Link == LinkKind.Cable && (endpoint.Key.Slot != null || endpoint.Key.Child != null))
            throw new DeviceException(Failure.Unsupported);
        return audio ? (byte)0xff : (byte)(endpoint.Key.Slot ?? 0xff);
    }

    internal static async Task<Observation> ReadAsync(IHidPlusSession session, Endpoint endpoint, HidTarget target,
        TimeProvider time, CancellationToken token)
    {
        bool audio = target.Protocol == HidProtocol.HidPlusAudio;
        byte address = Address(endpoint, target);
        var hint = !audio && target.Slots <= 1 ? endpoint.ReadSessionHint : null;
        FeatureHint? prior = null;
        // Consume before the first transfer so any cancellation, protocol
        // error or identity failure returns the next read to full discovery.
        if (hint != null) Preferred.Remove(hint, out prior);
        int size = target.Collection.OutputLength;
        bool activeReceiver = endpoint.AutomaticRead && endpoint.Link == LinkKind.Receiver;
        long started = time.GetTimestamp();
        async Task<ReadOnlyMemory<byte>> Send(Request request, CancellationToken? limit = null)
        {
            var ct = limit ?? token;
            ct.ThrowIfCancellationRequested();
            // Do not start another exchange on delayed activity. In particular
            // two slow USB-local checks must never release a late radio query.
            if (activeReceiver && time.GetElapsedTime(started) >=
                TimeSpan.FromMilliseconds(request.IsReceiverCheck || request.IsPing ? 400 : 1800))
                throw new DeviceException(Failure.Timeout);
            var data = await session.ExchangeAsync(request, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            request.Check(data.Span);
            return data;
        }
        async Task<byte> Find(ushort id, CancellationToken? limit = null)
        {
            var data = await Send(Request.Discover(size, address, id), limit).ConfigureAwait(false);
            byte index = data.Span[4];
            if (index > 0x7f) throw new DeviceException(Failure.InvalidReport);
            return index;
        }

        if (activeReceiver && RequiresReceiverCheck(target.Collection.Pid))
        {
            await Send(Request.ReceiverCapacity()).ConfigureAwait(false);
            await Send(Request.FirstPairing()).ConfigureAwait(false);
        }
        await Send(Request.Ping(size, address)).ConfigureAwait(false);
        byte info = 0;
        byte type = 0;
        string? child = null;
        DeviceKind? kind = null;
        if (!audio && endpoint.Link == LinkKind.Receiver)
        {
            info = await Find(Info).ConfigureAwait(false);
            if (info != 0)
            {
                var identity = await Send(Request.Get(size, address, info, Info)).ConfigureAwait(false);
                child = IdentityDigest(identity.Span, endpoint.BusId);
            }
            if (child == null && (activeReceiver || target.Slots > 1 || endpoint.Key.Child != null))
                return Observation.Fault(Failure.Unavailable);
            // A replacement cannot inherit the old mouse's permission or
            // history. A user-initiated trial may verify the new owner below.
            if (activeReceiver && endpoint.Key.Child != null && endpoint.Key.Child != child)
                return Observation.Fault(Failure.InvalidReport);

            type = await Find(Type).ConfigureAwait(false);
            if (type != 0)
            {
                if (type == info) throw new DeviceException(Failure.InvalidReport);
                var description = await Send(Request.Get(size, address, type, Type)).ConfigureAwait(false);
                if (activeReceiver && description.Span[4] != 3) return Observation.Fault(Failure.Unsupported);
                kind = description.Span[4] switch
                {
                    0 or 2 => DeviceKind.Keyboard, 3 or 5 => DeviceKind.Mouse, 8 => DeviceKind.Headset,
                    10 or 11 or 12 => DeviceKind.Gamepad, _ => null
                };
            }
            else if (activeReceiver) return Observation.Fault(Failure.Unsupported);
        }

        // A missing feature (index zero) is the only reason to try the next one.
        // A busy or sleeping device never triggers a sweep across other commands.
        bool remembered = prior != null && prior.Port == target.Collection && prior.Companion == target.Companion &&
            prior.Child == child && endpoint.Key.Child == child;
        ushort selected = remembered ? prior!.Feature : Unified;
        byte index = await Find(selected).ConfigureAwait(false);
        // A vanished feature can mean a firmware or device change. Do not
        // attempt a second search on this poll or use an old index.
        if (remembered && index == 0) return Observation.Fault(Failure.Unavailable);
        if (index == 0) { selected = Standard; index = await Find(selected).ConfigureAwait(false); }
        if (index == 0) { selected = Voltage; index = await Find(selected).ConfigureAwait(false); }
        if (index == 0 && audio) { selected = Adc; index = await Find(selected).ConfigureAwait(false); }
        if (index == 0) return Observation.Fault(Failure.Unsupported);
        if (index == info || index == type) throw new DeviceException(Failure.InvalidReport);
        bool percent = false;
        byte levels = 0;
        if (selected is Unified or Standard)
        {
            var caps = await Send(Request.Get(size, address, index, selected, capabilities: true)).ConfigureAwait(false);
            // 1000 declares a count, 1004 a mask. Both carry a precision flag.
            // A coarse preset such as 30 must not start a percentage trend.
            levels = caps.Span[4];
            percent = (caps.Span[5] & 2) != 0 && (selected == Unified || levels >= 10);
        }
        var status = await Send(Request.Get(size, address, index, selected)).ConfigureAwait(false);
        var reading = Decode(selected, status.Span[4..], percent, time.GetUtcNow(), levels);
        if (reading.Error != Failure.None) return reading;
        string? physical = null;
        if (child != null)
        {
            var check = await Send(Request.Get(size, address, info, Info)).ConfigureAwait(false);
            if (child != IdentityDigest(check.Span, endpoint.BusId))
                return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            physical = IdentityDigest(check.Span, bus: null);
        }
        else if (endpoint.Link == LinkKind.Cable && !endpoint.SkipPhysicalIdentityProbe)
        {
            // Only after a good reading, once per direct connection. Never retry
            // or let an optional getter consume the transport's full timeout.
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(token);
            probe.CancelAfter(TimeSpan.FromMilliseconds(300));
            try
            {
                info = await Find(Info, probe.Token).ConfigureAwait(false);
                if (info != 0 && info != index)
                {
                    var identity = await Send(Request.Get(size, address, info, Info), probe.Token).ConfigureAwait(false);
                    physical = IdentityDigest(identity.Span, bus: null);
                }
            }
            catch (Exception ex) when (!token.IsCancellationRequested && DeviceErrors.From(ex) is
                Failure.Timeout or Failure.Unsupported or Failure.InvalidReport or Failure.Busy or
                Failure.Unavailable or Failure.AccessDenied)
            {
                // Keep the battery reading, but never mask removal, revocation or session cancellation.
            }
            token.ThrowIfCancellationRequested();
        }
        if (hint != null && selected is Standard or Voltage && (endpoint.Link == LinkKind.Cable || child != null))
            Preferred.AddOrUpdate(hint, new(target.Collection, target.Companion, child, selected));
        return reading with { BindingToken = child, ReportedKind = kind, PhysicalIdentity = physical };
    }

    private static string? IdentityDigest(ReadOnlySpan<byte> frame, string? bus)
    {
        // DeviceInfo: entity count, four-byte unit ID, transports, six-byte model ID.
        // A model number alone cannot distinguish two identical mice. Never log the unit ID.
        if (frame.Length != 20 || frame[4] is 0 or 0xff) return null;
        var unit = frame[5..9];
        var model = frame[11..17];
        if (!unit.ContainsAnyExcept((byte)0) || !unit.ContainsAnyExcept((byte)0xff) ||
            !model.ContainsAnyExcept((byte)0) || !model.ContainsAnyExcept((byte)0xff)) return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // Preserve the original bus-specific child key byte for byte. The
        // independent unit digest cannot authorize access to a different slot.
        if (bus != null) hash.AppendData(Encoding.UTF8.GetBytes("PeriDock/HidPlus/" + bus));
        else hash.AppendData("PeriDock/PhysicalIdentity/Logitech/HidPlus/v1/"u8);
        hash.AppendData(unit);
        hash.AppendData(model);
        return Convert.ToHexString(hash.GetHashAndReset().AsSpan(0, 16));
    }

    internal static Observation Decode(ushort feature, ReadOnlySpan<byte> data, bool supportsPercent, DateTimeOffset now,
        byte levels = 0)
    {
        if (data.Length < 3) return Observation.Fault(Failure.InvalidReport);
        if (feature is Voltage or Adc)
        {
            int mv = BinaryPrimitives.ReadUInt16BigEndian(data);
            if (feature == Adc && data[2] == 0)
                return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            if (mv is < 2000 or > 5500) return Observation.Fault(Failure.InvalidReport);
            if (feature == Adc)
            {
                if (data[2] is not (1 or 3 or 7)) return Observation.Fault(Failure.InvalidReport);
                var chargeState = data[2] == 1 ? ChargeState.Discharging :
                    data[2] == 3 ? ChargeState.Charging : ChargeState.Full;
                return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now,
                    chargeState, Volts: mv / 1000m));
            }
            var status = (data[2] & 0x80) == 0 ? ChargeState.Discharging :
                (data[2] & 7) switch { 0 => ChargeState.Charging, 1 => ChargeState.Full, _ => ChargeState.Unknown };
            return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now, status, Volts: mv / 1000m));
        }
        if (feature is not (Unified or Standard) || data[0] > 100) return Observation.Fault(Failure.InvalidReport);
        var charge = data[2] switch
        {
            0 => ChargeState.Discharging, 1 or 2 => ChargeState.Charging, 3 => ChargeState.Full,
            4 when feature == Standard => ChargeState.Charging, _ => ChargeState.Unknown
        };
        if (charge == ChargeState.Unknown) return Observation.Fault(Failure.InvalidReport);
        if (feature == Unified && data[1] != 0 && (!supportsPercent || data[0] == 0))
        {
            // A report cannot advertise a level not present in the feature mask.
            if ((levels & data[1]) != data[1]) return Observation.Fault(Failure.InvalidReport);
            BatteryTier? tier = data[1] switch
            {
                1 or 2 => BatteryTier.Low, 4 => BatteryTier.High, 8 => BatteryTier.Full, _ => null
            };
            if (tier == null) return Observation.Fault(Failure.InvalidReport);
            return Observation.Report(new Cell(Cell.Main, null, tier, Origin.VendorHid, now, now, charge));
        }
        if (data[0] == 0 || feature == Unified && !supportsPercent)
        {
            // When the gauge is unavailable, accept only an explicit charge
            // indication. 0 means unknown, even for a full battery.
            if (charge == ChargeState.Charging)
                return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now, charge)
                    { ChargeOnly = true });
            if (charge == ChargeState.Full)
                return Observation.Report(new Cell(Cell.Main, null, BatteryTier.Full, Origin.VendorHid, now, now, charge));
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        }
        if (feature == Standard && !supportsPercent)
        {
            // Approximate bands used by HID++ hosts. Treat 30 as normal.
            var tier = charge == ChargeState.Full ? BatteryTier.Full :
                data[0] < 30 ? BatteryTier.Low : data[0] <= 80 ? BatteryTier.Medium : BatteryTier.High;
            return Observation.Report(new Cell(Cell.Main, null, tier, Origin.VendorHid, now, now, charge));
        }
        return Observation.Report(new Cell(Cell.Main, data[0], null, Origin.VendorHid, now, now, charge));
    }
}
