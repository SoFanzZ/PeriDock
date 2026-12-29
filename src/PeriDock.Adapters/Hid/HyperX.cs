using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class HyperX
{
    internal static HidProfile[] Profiles() =>
    [
        Mouse(0x0f98, "Haste 2 Wireless", 2120),
        new(0x03f0, 0x0d97, null, ["HyperX Pulsefire Haste 2 Wireless"], "HyperX Pulsefire Haste 2 Wireless",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.Haste2, new(0xff00, 1, 64, 64, 64, 2), "wdm-376",
            Reports: new(0x50, 0x51)) { ReviewedForAutomatic = true },
        Mouse(0x0ab5, "Haste 2 Core Wireless", 2350),
        Mouse(0x0da0, "Haste 2 Mini", 401),
        Mouse(0x06bf, "Saga Pro", 3316),
        Original(0x028e, LinkKind.Receiver),
        Original(0x048e, LinkKind.Cable) with { Reports = new(0, 0), ReviewedForAutomatic = true },
        new(0x0951, 0x16e1, null, ["HyperX Pulsefire Dart"], "HyperX Pulsefire Dart",
            DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.Pulsefire, new(0xff00, 1, 65, 65, 65, 2), "wdm-514"),
        Cloud(0x05b7, 4714), Cloud(0x0fcc, 692),
        new(0x03f0, 0x0ac1, null, ["HyperX Cloud Flight 2 Wireless"], "HyperX Cloud Flight 2 Wireless",
            DeviceKind.Headset, LinkKind.Receiver, HidProtocol.CloudFlight2, new(0xff90, 0xff00, 64, 64, 0, 3),
            "wdm-592", new(0xff13, 1, 62, 62, 0, 3), Capabilities: Capability.Percent) { ReviewedForAutomatic = true },
        ClassicHeadset(0x16ea, 5, "HyperX Cloud Flight S", 796),
        ClassicHeadset(0x1718, 3, "HyperX Cloud II Wireless", 573),
        .. LegacyAudio(),
        new(0x03f0, 0x098d, null, ["HyperX Cloud Alpha Wireless"], "HyperX Cloud Alpha Wireless",
            DeviceKind.Headset, LinkKind.Receiver, HidProtocol.CloudAlpha, new(0xff43, 0x0202, 31, 31, 0, 3),
            "wdm-532", Capabilities: Capability.Percent)
    ];

    private static HidProfile ClassicHeadset(ushort pid, int mi, string name, int source) =>
        new(0x0951, pid, null, [name], name, DeviceKind.Headset, LinkKind.Receiver, HidProtocol.CloudClassic,
            new(0xff13, 1, 62, 62, 0, mi), "wdm-" + source, Reports: new(0x06, 0x0b));

    private static HidProfile Mouse(ushort pid, string suffix, int source)
    {
        string name = "HyperX Pulsefire " + suffix;
        var port = pid == 0x0da0 ? new HidShape(0xff90, 0xff00, 64, 64, 64, 2)
            : new HidShape(0xff00, 1, 64, 64, 64, pid == 0x06bf ? 3 : 2);
        return new(0x03f0, pid, null, [name], name, DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.Haste2,
            port, "wdm-" + source);
    }

    private static HidProfile Original(ushort pid, LinkKind link) => new(0x03f0, pid, null,
        ["HyperX Pulsefire Haste Wireless"], "HyperX Pulsefire Haste Wireless",
        DeviceKind.Mouse, link, HidProtocol.Pulsefire, new(0xff00, 1, 65, 65, 0, 2), "wdm-1009");

    // Neither cable needs the radio link probe. Require an unambiguous
    // status report in each direction, with the Windows ID byte included.
    internal static bool ReviewedCable(HidProfile profile) =>
        profile is { Vid: 0x03f0, Revision: null, Kind: DeviceKind.Mouse, Link: LinkKind.Cable,
            Companion: null, SecondRole: null, Slots: 0, StatusProduct: null, Vendor: Vendor.Other } &&
        profile.Capabilities == (Capability.Percent | Capability.Charging) && profile switch
        {
            { Pid: 0x0d97, Protocol: HidProtocol.Haste2, Source: "wdm-376", Reports: { Output: 0x50, Input: 0x51 },
                Products: ["HyperX Pulsefire Haste 2 Wireless"], Model: "HyperX Pulsefire Haste 2 Wireless" } =>
                profile.Channel == new HidShape(0xff00, 1, 64, 64, 64, 2),
            { Pid: 0x048e, Protocol: HidProtocol.Pulsefire, Source: "wdm-1009", Reports: { Output: 0, Input: 0 },
                Products: ["HyperX Pulsefire Haste Wireless"], Model: "HyperX Pulsefire Haste Wireless" } =>
                profile.Channel == new HidShape(0xff00, 1, 65, 65, 0, 2),
            _ => false
        };

    private static HidProfile Cloud(ushort pid, int source) => new(0x03f0, pid, null,
        ["HyperX Cloud III Wireless"], "HyperX Cloud III Wireless",
        DeviceKind.Headset, LinkKind.Receiver, HidProtocol.CloudIII, new(0xff13, 1, 62, 62, 0, 3),
        "wdm-" + source, Capabilities: Capability.Percent);

    // Windows includes report ID zero for an unnumbered Pulsefire report. Keep it in
    // both directions. A queued level, event or wake acknowledgement is not link proof.
    private static StatusRequest Query(int size, byte[] bytes, byte[] response)
    {
        var output = new byte[size];
        bytes.CopyTo(output, 0);
        return new(HidExchange.Output, output, size,
            frame => frame.Length == size && frame.Span.StartsWith(response));
    }

    internal static StatusRequest Request(HidTarget target)
    {
        var protocol = target.Protocol;
        if (target.Link == LinkKind.Cable && protocol is HidProtocol.Pulsefire or HidProtocol.Haste2)
            return Battery(protocol);
        if (target.Link != LinkKind.Receiver) throw new DeviceException(Failure.Unsupported);
        var probe = protocol switch
        {
            HidProtocol.Haste2 or HidProtocol.CloudFlight2 => Query(64, [0x52, 1], [0x53, 1]),
            HidProtocol.Pulsefire => Query(65, [0, 0x46], [0, 0x46, 0, 0, 1]),
            HidProtocol.CloudIII => Query(62, [0x66, 0x82], [0x66, 0x82]),
            HidProtocol.CloudAlpha => Query(31, [0x21, 0xbb, 3], [0x21, 0xbb, 3]),
            _ => throw new DeviceException(Failure.Unsupported)
        };
        return probe with
        {
            FollowUp = frame =>
            {
                if (!probe.IsReply(frame)) throw new DeviceException(Failure.InvalidReport);
                int index = protocol switch
                {
                    HidProtocol.Pulsefire => 5,
                    HidProtocol.CloudAlpha => 3,
                    _ => 2
                };
                byte link = frame.Span[index];
                if (link > 1) throw new DeviceException(Failure.InvalidReport);
                // Cloud Alpha's online reply 21 BB 03 00 can be identical to
                // its padded probe. It is only a gate to a different opcode.
                // A link frame alone never supplies an observation. An echoed
                // level request is also rejected below.
                if (link == (protocol == HidProtocol.CloudAlpha ? 1 : 0))
                    throw new DeviceException(Failure.Disconnected);
                return Battery(protocol);
            }
        };
    }

    private static StatusRequest Battery(HidProtocol protocol) => protocol switch
    {
        HidProtocol.Haste2 or HidProtocol.CloudFlight2 => Query(64, [0x50, 2], [0x51, 2]),
        HidProtocol.Pulsefire => PulsefireLevel(),
        // The dongle can send an empty sleep frame immediately before the actual reply.
        HidProtocol.CloudIII => new(HidExchange.Output, CloudLevel(), 62, frame => frame.Length == 62 &&
            frame.Span[0] == 0x66 && frame.Span[1] == 0x89 && (frame.Span[2] | frame.Span[3]) != 0),
        HidProtocol.CloudAlpha => AlphaLevel(),
        _ => throw new DeviceException(Failure.Unsupported)
    };

    private static StatusRequest PulsefireLevel()
    {
        // The original Haste replies on the same unnumbered command.
        // Ignore a looped-back request while waiting for the real packet.
        var command = new byte[65];
        command[1] = 0x51;
        return new(HidExchange.Output, command, command.Length,
            frame => frame.Length == 65 && frame.Span is [0, 0x51, 0, 0, ..] &&
                frame.Span[4..].ContainsAnyExcept((byte)0));
    }

    private static StatusRequest AlphaLevel()
    {
        var request = Query(31, [0x21, 0xbb, 0x0b], [0x21, 0xbb, 0x0b]);
        // Skip a padded echo so a real answer can arrive in the same read window.
        return request with { IsReply = frame => request.IsReply(frame) && frame.Span[3..].ContainsAnyExcept((byte)0) };
    }

    private static byte[] CloudLevel()
    {
        var bytes = new byte[62];
        bytes[0] = 0x66;
        bytes[1] = 0x89;
        return bytes;
    }

    internal static Observation Decode(HidProtocol protocol, ReadOnlyMemory<byte> reply, DateTimeOffset now)
    {
        if (!Battery(protocol).IsReply(reply)) return Observation.Fault(Failure.InvalidReport);
        var data = reply.Span;
        // A header alone is insufficient evidence for an empty battery.
        // Retain a real zero if the device reports charging or telemetry.
        if (protocol == HidProtocol.Haste2 && !data[2..8].ContainsAnyExcept((byte)0))
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var (level, status) = protocol switch
        {
            HidProtocol.Haste2 => (data[2], (int)data[3]),
            HidProtocol.Pulsefire => (data[5], (int)data[6]),
            HidProtocol.CloudIII => (data[4], -1),
            // Do not infer charging from the cable/phase bytes of this model.
            HidProtocol.CloudFlight2 => (data[2], -1),
            _ => (data[3], -1)
        };
        if (level == 0xff || protocol == HidProtocol.Pulsefire && level == 0)
            return Observation.Fault(Failure.Pending, LinkState.Online);
        if (level > 100 || status is not (-1 or 0 or 1 or 2 or 3 or 0xff))
            return Observation.Fault(Failure.InvalidReport);
        var charge = status switch
        {
            0 => ChargeState.NotCharging, 1 => ChargeState.Charging, 2 => ChargeState.Full,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge))
            with { ConfirmAfterWake = protocol == HidProtocol.Haste2 };
    }
}
