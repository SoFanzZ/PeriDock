using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static class Retro87
{
    // The adapter shares a VID/PID with an Ultimate controller. A keyboard descriptor
    // is required for identification only. The only I/O is on the MI2 vendor channel.
    internal static HidProfile[] Profiles() =>
    [
        new(0x2dc8, 0x202e, null, ["8BitDo Retro 87 Adapter X"], "8BitDo Retro 87 X", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.Retro87, new(0xffa0, 1, 64, 64, 0, 2), "wdm-763",
            new(1, 6, 9, 2, 0, 1), Capabilities: Capability.Percent, Reports: new(0x81, 2)),
        new(0x2dc8, 0x2028, null, ["8BitDo Retro 87 Keyboard X"], "8BitDo Retro 87 X", DeviceKind.Keyboard,
            LinkKind.Cable, HidProtocol.Retro87, new(0xffa0, 1, 64, 64, 0, 2), "wdm-1236",
            new(1, 6, 9, 2, 0, 1), Capabilities: Capability.Percent, Reports: new(0x81, 2))
            { ReviewedForAutomatic = true }
    ];

    internal static bool ReviewedCable(HidProfile profile) =>
        profile is { Vid: 0x2dc8, Pid: 0x2028, Link: LinkKind.Cable, Kind: DeviceKind.Keyboard,
            Products: ["8BitDo Retro 87 Keyboard X"], Capabilities: Capability.Percent, Reports: { Output: 0x81, Input: 2 } } &&
        profile.Channel == new HidShape(0xffa0, 1, 64, 64, 0, 2) && profile.Companion == new HidShape(1, 6, 9, 2, 0, 1);

    private static bool Matches(ReadOnlySpan<byte> reply, bool link)
    {
        if (reply.Length != 64) return false;
        if (reply is [2, 4, 0xc0, ..]) throw new DeviceException(Failure.Disconnected);
        return reply is [2, 4, 3, _, _, 0, 0, 0, 0, 0, ..] &&
            (link ? reply[3] == 0x0b && reply[4] == 1 : reply[3] == 0x0a && reply[4] == 6);
    }

    internal static StatusRequest Request(bool link)
    {
        var packet = new byte[64];
        packet[0] = 0x81;
        packet[1] = 4;
        packet[2] = link ? (byte)0x0b : (byte)0x0a;
        return new(HidExchange.Output, packet, 64, data => Matches(data.Span, link))
        {
            FollowUp = link ? CheckLink : null
        };
    }

    private static StatusRequest CheckLink(ReadOnlyMemory<byte> data)
    {
        if (!Matches(data.Span, true) || data.Span[10] > 1) throw new DeviceException(Failure.InvalidReport);
        if (data.Span[10] == 0) throw new DeviceException(Failure.Disconnected);
        return Request(false);
    }

    internal static Observation Decode(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!Matches(data, false) || data[10] > 100) return Observation.Fault(Failure.InvalidReport);
        return Observation.Report(new Cell(Cell.Main, data[10], null, Origin.VendorHid, now, now));
    }
}
