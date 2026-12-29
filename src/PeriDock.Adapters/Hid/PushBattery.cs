using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// A few otherwise active protocols also send unsolicited battery status.
// Approval to listen never enables their request/reply or charging commands.
public static class PushBattery
{
    private static bool Approved(HidProtocol protocol, ushort vid, ushort pid, DeviceKind kind,
        string model, HidShape input, HidShape? companion) => (protocol, vid, pid, kind, model) switch
    {
        (HidProtocol.CloudFlight2, 0x03f0, 0x0ac1, DeviceKind.Headset, "HyperX Cloud Flight 2 Wireless") =>
            input == new HidShape(0xff90, 0xff00, 64, 64, 0, 3) && companion == new HidShape(0xff13, 1, 62, 62, 0, 3),
        (HidProtocol.MchoseMc, 0x3837, 0x6011, DeviceKind.Headset, "MCHOSE V9 Pro 2") =>
            input == new HidShape(0xff07, 0x0222, 64, 64, 0, 3) && companion == null,
        (HidProtocol.MchoseV9, 0x291d, 0x385d, DeviceKind.Headset, "MCHOSE V9 Pro") =>
            input == new HidShape(0xff90, 1, 64, 64, 0, 0) && companion == new HidShape(0xff21, 1, 2, 2, 16, 0),
        (HidProtocol.RazerAudio, 0x1532, 0x057a, DeviceKind.Headset, "Razer BlackShark V3") =>
            input == new HidShape(0xff14, 1, 64, 64, 0, 5) && companion == new HidShape(0xff13, 1, 62, 62, 0, 5),
        (HidProtocol.Keychron8K, 0x3434, 0xd028, DeviceKind.Mouse, "Keychron Ultra-Link 8K") =>
            input == new HidShape(0xffc1, 1, 64, 64, 0, 4) && companion == new HidShape(0x008c, 1, 33, 33, 0, 3),
        (HidProtocol.ByV4, 0x391d, 0x2a03, DeviceKind.Keyboard, "VGN V98Pro V4 8K") =>
            input == new HidShape(0xff60, 0x61, 64, 64, 0, 3) && companion == null,
        (HidProtocol.ByV4, 0x391d, 0x2a04, DeviceKind.Keyboard, "VGN V98Pro V4") =>
            input == new HidShape(0xff60, 0x61, 64, 64, 0, 1) && companion == null,
        (_, 0x1038, _, DeviceKind.Headset, _) => NovaPush.Approved(protocol, pid, model, input, companion),
        _ => false
    };

    internal static bool Supports(HidProfile profile) =>
        profile is { ReviewedForAutomatic: true, Preview: true, Link: LinkKind.Receiver, Revision: null,
            Slots: 0, SecondRole: null, Reports: null } &&
        Approved(profile.Protocol, profile.Vid, profile.Pid, profile.Kind, profile.Model, profile.Channel, profile.Companion) &&
        profile.Protocol switch
        {
            // The runtime gate additionally requires this exact product and a single mouse.
            HidProtocol.Keychron8K => profile.HasName("Keychron M6 8K"),
            HidProtocol.RazerAudio => profile.Products is ["BlackShark V3 HID"],
            HidProtocol.MchoseV9 => profile.Products is ["MCHOSE V9 PRO"],
            HidProtocol.ByV4 => profile.Products is [var name] && name == profile.Model + " 2.4G Dongle",
            _ => profile.Products.Length == 1 && profile.Products[0] == profile.Model
        };

    // The catalog verifies the exact product string, channel and companion layouts
    // before projecting a target. This check alone does not grant access.
    public static bool Supports(HidTarget target)
    {
        if (target is not { RequiresPreview: true, Link: LinkKind.Receiver, Slots: 0, Reports: null }) return false;
        var port = target.Collection;
        if (target.Companion is { } other && (other.Vid != port.Vid || other.Pid != port.Pid ||
            other.Revision != port.Revision || other.HandleKey == port.HandleKey)) return false;
        static HidShape Shape(HidInterface p) => new(p.Page, p.Usage, p.InputLength, p.OutputLength, p.FeatureLength, p.Interface);
        return Approved(target.Protocol, port.Vid, port.Pid, target.Kind, target.Model, Shape(port),
            target.Companion == null ? null : Shape(target.Companion));
    }

    // Never fall back to the command port when a separate sync port is absent.
    internal static HidInterface Input(HidTarget target)
    {
        if (!target.PushOnly || !Supports(target)) throw new DeviceException(Failure.Unsupported);
        return NovaPush.UsesSyncPort(target.Protocol)
            ? target.Companion ?? throw new DeviceException(Failure.Unsupported) : target.Collection;
    }

    internal static StatusRequest Listen(HidTarget target, StatusQuery query)
    {
        if (!target.PushOnly || query != StatusQuery.Battery || !Supports(target))
            throw new DeviceException(Failure.Unsupported);
        if (NovaPush.UsesSyncPort(target.Protocol)) return NovaPush.Listen(target.Protocol);
        return new(HidExchange.Listen, [], 64, frame => HasHeader(target.Protocol, frame.Span));
    }

    // Filter frequent heartbeat traffic and the manufacturer's solicited replies
    // before constructing observations or touching a freshness deadline.
    private static bool HasHeader(HidProtocol protocol, ReadOnlySpan<byte> frame) =>
        frame.Length == 64 && protocol switch
        {
            HidProtocol.CloudFlight2 => frame is [0xfb, 0x13, 0, ..] or [0xfb, 0x0a, 0 or 1, ..],
            HidProtocol.MchoseMc => frame is [0x55, 0xaa, 1, 0 or 1, 3, 0, 4, 0x22, ..],
            HidProtocol.MchoseV9 => HeadsetStatus.BlkPush(protocol, frame),
            HidProtocol.RazerAudio => frame is [2, 2, 0x60, 0, 0, 0, 5, 0, 0, 0x80, 0x21, 2, 1, ..],
            HidProtocol.Keychron8K => frame is [0xb6, 0xe2, 1, 0 or 1, 0 or 1, ..],
            // A link-up heartbeat (FE 02 01) is not a reading. Ignore replies
            // to other apps (87), fragmented transfers (66) and configuration.
            HidProtocol.ByV4 => frame is [9, 0xfe, 5, <= 100, ..] or [9, 0xfe, 2, 0, ..],
            _ => false
        };

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!target.PushOnly || !Supports(target)) return Observation.Fault(Failure.InvalidReport);
        if (NovaPush.UsesSyncPort(target.Protocol)) return NovaPush.Decode(target.Protocol, frame, now);
        if (!HasHeader(target.Protocol, frame)) return Observation.Fault(Failure.InvalidReport);
        int level;
        var charge = ChargeState.Unknown;
        switch (target.Protocol)
        {
            case HidProtocol.CloudFlight2:
                // Link transitions invalidate the old reading, but the polarity of
                // FB 0A differs between sources. FB 13 byte 4 is not a charge bit.
                if (frame[1] == 0x0a) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
                level = frame[3];
                break;
            case HidProtocol.MchoseMc:
                return HeadsetStatus.McStatus(frame, now, Origin.PassiveHid);
            case HidProtocol.MchoseV9:
                return HeadsetStatus.BlkStatus(target.Protocol, frame, now, Origin.PassiveHid);
            case HidProtocol.ByV4:
                if (frame[2] == 2) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                // Do not infer charging from the flags on unverified firmware.
                level = frame[3];
                break;
            case HidProtocol.RazerAudio:
                if (!RazerAudio.Matches(target, frame, 0x21, pushed: true))
                    return Observation.Fault(Failure.InvalidReport);
                level = frame[13];
                if (level == 0xff) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                break;
            case HidProtocol.Keychron8K:
                if (frame[3] == 0) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                level = frame[5];
                charge = frame[4] == 1 ? ChargeState.Charging : ChargeState.NotCharging;
                break;
            default: return Observation.Fault(Failure.InvalidReport);
        }
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.PassiveHid, now, now, charge));
    }
}
