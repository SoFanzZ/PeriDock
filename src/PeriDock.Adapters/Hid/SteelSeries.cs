using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static class SteelSeries
{
    internal static HidProfile[] Profiles() =>
    [
        new(0x1038, 0x1646, null, ["Apex Pro TKL Wireless Gen 3"], "Apex Pro TKL Wireless Gen 3",
            DeviceKind.Keyboard, LinkKind.Cable, HidProtocol.Aerox, new(0xffc0, 1, 65, 65, 642, 3),
            "wdm-4748", new(0xffc1, 1, 65, 0, 0, 4), Reports: new(0, 0)) { ReviewedForAutomatic = true },
        Mouse(0x1838, "SteelSeries Aerox 3 Wireless", 5165),
        Mouse(0x183a, "SteelSeries Aerox 3 Wireless", 612) with { Reports = new(0, 0), ReviewedForAutomatic = true },
        Mouse(0x1878, "CS2 Dragon Lore WL Mouse", 1124),
        Mouse(0x1890, "Aerox 3 Wireless Gen 2", 426),
        Mouse(0x1852, "SteelSeries Aerox 5 Wireless", 2570),
        Mouse(0x185c, "Aerox 5 WL Lightfall Edition", 3747),
        Mouse(0x1874, "Aerox 9 Wireless WOW Edition", 2217),
        Mouse(0x1860, "Aerox 5 WL Diablo IV Edition", 2333),
        Mouse(0x1840, "SteelSeries Prime Wireless", 1441),
        Mouse(0x1848, "SteelSeries Prime Mini Wireless", 418),
        Audio(0x220e, "Arctis 7+", HidProtocol.Arctis7Plus, 342),
        Audio(0x22a1, "Arctis Nova 7", HidProtocol.Nova7, 3295),
        Audio(0x22a5, "Arctis Nova 7X", HidProtocol.Nova7, 4053),
        Audio(0x22a7, "Arctis Nova 7P", HidProtocol.Nova7, 4183),
        Audio(0x2269, "Arctis Nova 3P Wireless", HidProtocol.Nova5, 2482),
        Audio(0x226d, "Arctis Nova 3X Wireless", HidProtocol.Nova5, 4100),
        Audio(0x2264, "SteelSeries Arctis Nova 5X", HidProtocol.Nova5, 2678),
        Audio(0x230a, "Arctis GameBuds", HidProtocol.GameBuds, 1443),
        Audio(0x2317, "Arctis GameBuds X", HidProtocol.GameBuds, 2747),
        Hub(0x2270, "Arctis Nova Elite", 1975),
        Hub(0x2290, "Arctis Nova Pro Omni", 848)
    ];

    internal static bool ReviewedCable(HidProfile p) => p is
        { Vid: 0x1038, Revision: null, Protocol: HidProtocol.Aerox, Link: LinkKind.Cable,
            Reports: { Input: 0, Output: 0 }, StatusProduct: null, Products: [var name] } &&
        p.Model == name && p.Companion == new HidShape(0xffc1, 1, 65, 0, 0, 4) &&
        (p.Pid, p.Kind, name, p.Source) switch
        {
            (0x183a, DeviceKind.Mouse, "SteelSeries Aerox 3 Wireless", "wdm-612") =>
                p.Channel == new HidShape(0xffc0, 1, 65, 65, 513, 3),
            (0x1646, DeviceKind.Keyboard, "Apex Pro TKL Wireless Gen 3", "wdm-4748") =>
                p.Channel == new HidShape(0xffc0, 1, 65, 65, 642, 3),
            _ => false
        };

    private static HidProfile Mouse(ushort pid, string name, int issue) => new(0x1038, pid, null,
        [name], name, DeviceKind.Mouse, pid == 0x183a ? LinkKind.Cable : LinkKind.Receiver,
        pid == 0x1890 ? HidProtocol.Aerox2 : HidProtocol.Aerox,
        new(0xffc0, 1, 65, 65, 513, 3), $"wdm-{issue}", new(0xffc1, 1, 65, 0, 0, 4));

    private static HidProfile Audio(ushort pid, string name, HidProtocol protocol, int issue)
    {
        var capability = protocol switch
        {
            HidProtocol.GameBuds => Capability.Percent | Capability.MultipleCells,
            HidProtocol.Arctis7Plus => Capability.Tier | Capability.Charging,
            _ => Capability.Percent | Capability.Charging
        };
        return new(0x1038, pid, null, [name], name, DeviceKind.Headset, LinkKind.Receiver, protocol,
            new(0xffc0, 1, 65, 65, pid is 0x2269 or 0x226d ? 1025 : 515, 3),
            $"wdm-{issue}", new(0xff00, 1, 65, 65, 0, 5), Capabilities: capability)
        { ReviewedForAutomatic = pid is 0x2264 or 0x2269 or 0x226d or 0x22a1 or 0x22a5 or 0x22a7 };
    }

    private static HidProfile Hub(ushort pid, string name, int issue) => new(0x1038, pid, null,
        [name], name, DeviceKind.Headset, LinkKind.Receiver, HidProtocol.NovaHub,
        new(0xffc0, 1, 64, 64, 1036, 3), $"wdm-{issue}", new(0xff00, 1, 64, 64, 64, 3))
        { ReviewedForAutomatic = pid is 0x2270 or 0x2290 };

    private static bool UsesAerox(HidProtocol protocol) => protocol is HidProtocol.Aerox or HidProtocol.Aerox2;

    private static byte Command(HidTarget target) => target.Protocol switch
    {
        HidProtocol.Aerox or HidProtocol.Aerox2 => target.Link == LinkKind.Cable ? (byte)0x92 : (byte)0xd2,
        HidProtocol.Arctis7Plus or HidProtocol.Nova7 or HidProtocol.Nova5 or HidProtocol.GameBuds or HidProtocol.NovaHub => 0xb0,
        _ => throw new DeviceException(Failure.Unsupported)
    };

    internal static StatusRequest Request(HidTarget target)
    {
        bool hub = target.Protocol == HidProtocol.NovaHub;
        var request = new byte[hub ? 64 : 65];
        request[0] = hub ? (byte)1 : (byte)0;
        request[1] = Command(target);
        return new(HidExchange.Output, request, request.Length, frame => Header(target, frame.Span));
    }

    private static bool Header(HidTarget target, ReadOnlySpan<byte> frame)
    {
        bool hub = target.Protocol == HidProtocol.NovaHub;
        return frame.Length == (hub ? 64 : 65) && frame[0] == (hub ? 1 : 0) &&
            (frame[1] == Command(target) || UsesAerox(target.Protocol) && frame[1] == 0x40 && frame[2] == 0xff);
    }

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> packet, DateTimeOffset now)
    {
        if (!Header(target, packet)) return Invalid();
        if (UsesAerox(target.Protocol)) return AeroxLevel(target, packet, now);
        // The base station uses a numbered report. Other receivers expose an
        // unnumbered 64-byte report with a leading zero on Windows.
        if (target.Protocol == HidProtocol.NovaHub)
        {
            if (packet[14] == 1 || packet[15] == 1) return Offline();
            if (packet[14] != 8 || packet[15] is not (2 or 8)) return Invalid();
            if (packet[6] == 0 && packet[15] != 2) return Offline();
            return Percent(packet[6], packet[15] == 2, now);
        }
        var data = packet[1..];
        switch (target.Protocol)
        {
            case HidProtocol.GameBuds:
                return Buds(data, now);
            case HidProtocol.Arctis7Plus:
                if (data[1] == 1) return Offline();
                if (data[1] is not (2 or 3) || data[2] > 4 || data[3] > 1) return Invalid();
                var tier = data[2] switch
                {
                    0 => BatteryTier.Empty, 1 => BatteryTier.Low, 2 => BatteryTier.Medium,
                    3 => BatteryTier.High, _ => BatteryTier.Full
                };
                return Observation.Report(new Cell(Cell.Main, null, tier, Origin.VendorHid, now, now,
                    data[3] == 1 ? ChargeState.Charging : ChargeState.NotCharging) { Steps = new(data[2], 4) });
            case HidProtocol.Nova7:
                if (data[3] == 0) return Offline();
                if (data[3] is not (1 or 2 or 3 or 4 or 8)) return Invalid();
                return Percent(data[2], data[3] is 1 or 2, now);
            case HidProtocol.Nova5:
                if (data[1] == 2) return Offline();
                if (data[1] != 3 || data[4] > 1) return Invalid();
                return Percent(data[3], data[4] == 1, now);
            default: return Invalid();
        }
    }

    private static Observation Buds(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (data[3] is not (2 or 3) || data[4] is not (2 or 3)) return Invalid();
        bool left = data[3] == 3, right = data[4] == 3;
        if (!left && !right) return Offline();
        if (left && data[5] > 100 || right && data[6] > 100) return Invalid();
        // A full snapshot removes a bud which returned to its case. This
        // receiver does not provide a case level or per-bud charging evidence.
        var cells = new List<Cell>(2);
        if (left) cells.Add(new("left", data[5], null, Origin.VendorHid, now, now,
            ChargeState.Unknown, Position: BatteryPosition.Left));
        if (right) cells.Add(new("right", data[6], null, Origin.VendorHid, now, now,
            ChargeState.Unknown, Position: BatteryPosition.Right));
        return new(LinkState.Online, cells, IsSnapshot: true);
    }

    private static Observation AeroxLevel(HidTarget target, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (data[1] == 0x40) return Offline();
        if (target.Protocol == HidProtocol.Aerox2)
        {
            if (data[2] > 2) return Invalid();
            if (data[2] == 0 && data[3] == 0 && target.Link == LinkKind.Receiver) return Offline();
            if (data[3] == 0xff) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
            return Percent(data[3], data[2] == 1, now, full: data[2] == 2);
        }
        int step = data[2] & 0x7f;
        if (step == 0) return Offline();
        if (step > 21) return Invalid();
        return Percent((step - 1) * 5, (data[2] & 0x80) != 0, now);
    }

    private static Observation Percent(int value, bool charging, DateTimeOffset now, bool full = false)
    {
        if (value is < 0 or > 100) return Invalid();
        return Observation.Report(new Cell(Cell.Main, value, null, Origin.VendorHid, now, now,
            full ? ChargeState.Full : charging ? ChargeState.Charging : ChargeState.NotCharging));
    }

    private static Observation Offline() => Observation.Fault(Failure.Disconnected, LinkState.Offline);
    private static Observation Invalid() => Observation.Fault(Failure.InvalidReport);
}
