using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// 32 or 64 bytes + the unnumbered Windows HID prefix. Exactly one approved command per profile.
// The small status query and the first page of device information have different semantics.
internal static class Sonix
{
    // FEFC (AJAZZ / AULA) uses an unnumbered 32-byte response. The
    // activity-gated getter requests no page length or configuration.
    internal static StatusRequest ShortStatus() => new(HidExchange.Output,
        [0, 0xaa, 0x10, .. new byte[30]], 33, packet => ShortHeader(packet.Span)) { ExpectedReport = 0 };

    private static bool ShortHeader(ReadOnlySpan<byte> frame) =>
        frame.Length == 33 && frame is [0, 0x55, 0x10, ..] && frame[26] <= 100;

    internal static Observation DecodeShort(ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!ShortHeader(frame)) return Observation.Fault(Failure.InvalidReport);
        if (frame[3] == 0x18) return Decode(HidProtocol.SonixPage, frame, now);
        if (frame[26] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, frame[26], null, Origin.VendorHid, now, now));
    }

    internal static StatusRequest Request(HidProtocol protocol)
    {
        var payload = new byte[protocol == HidProtocol.SonixWide ? 65 : 33];
        switch (protocol)
        {
            case HidProtocol.SonixLevel:
                payload[1] = 0x20;
                payload[2] = 1;
                payload[^1] = 0x21;
                break;
            case HidProtocol.SonixPage:
            case HidProtocol.SonixWide:
            case HidProtocol.SonixInfo:
                payload[1] = 0xaa;
                payload[2] = 0x10;
                payload[3] = 0x18;
                break;
            default: throw new DeviceException(Failure.Unsupported);
        }
        return new(HidExchange.Output, payload, payload.Length,
            reply => Header(protocol, reply.Span) && !reply.Span.SequenceEqual(payload));
    }

    private static bool Header(HidProtocol protocol, ReadOnlySpan<byte> frame) =>
        frame.Length == (protocol == HidProtocol.SonixWide ? 65 : 33) && frame[0] == 0 && protocol switch
        {
            HidProtocol.SonixLevel => frame[1] == 0x20 && frame[2] == 1 && frame[3] == 0,
            HidProtocol.SonixInfo or HidProtocol.SonixPage or HidProtocol.SonixWide =>
                frame[1] == 0x55 && frame[2] == 0x10 && frame[3] == 0x18 &&
                frame[4] == 0 && frame[5] == 0,
            _ => false
        };

    internal static Observation Decode(HidProtocol protocol, ReadOnlySpan<byte> frame, DateTimeOffset now,
        ushort? product = null)
    {
        if (!Header(protocol, frame)) return Observation.Fault(Failure.InvalidReport);
        int level;
        ChargeState charge = ChargeState.Unknown;
        if (protocol == HidProtocol.SonixLevel)
        {
            int sum = 0;
            foreach (var value in frame[..^1]) sum += value;
            if ((sum & 255) != frame[^1]) return Observation.Fault(Failure.InvalidReport);
            level = frame[4];
        }
        else
        {
            if (product != null && (protocol != HidProtocol.SonixPage ||
                BinaryPrimitives.ReadUInt16LittleEndian(frame[13..]) != 0x0c45 ||
                BinaryPrimitives.ReadUInt16LittleEndian(frame[15..]) != product))
                return Observation.Fault(Failure.Unsupported);
            // Only this manufacturer/product pair has documented X87 charge semantics.
            if (protocol == HidProtocol.SonixInfo && (BinaryPrimitives.ReadUInt16LittleEndian(frame[21..]) != 2 ||
                BinaryPrimitives.ReadUInt16LittleEndian(frame[23..]) != 5))
                return Observation.Fault(Failure.Unsupported);
            if (frame[25] != 2) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            level = frame[26];
            if (protocol == HidProtocol.SonixInfo) charge = frame[27] switch
            {
                0 => ChargeState.NotCharging, 1 => ChargeState.Charging, 2 => ChargeState.Full,
                _ => ChargeState.Unknown
            };
        }
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge));
    }
}
