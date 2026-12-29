using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static class HeadsetStatus
{
    internal static HidProfile[] Profiles() =>
    [
        N9(0x1262, "ULTIMATE", 1097), N9(0x12d4, "PRO", 1621), N9(0x12d6, "Ultra", 3240),
        new(0x3837, 0x6045, null, ["MCHOSE X9"], "MCHOSE X9", DeviceKind.Headset, LinkKind.Receiver,
            HidProtocol.MHub, new(0xff90, 1, 64, 64, 0, 0), "wdm-437", new(0xff21, 1, 2, 16, 16, 0)),
        new(0x291d, 0x385d, null, ["MCHOSE V9 PRO"], "MCHOSE V9 Pro", DeviceKind.Headset, LinkKind.Receiver,
            HidProtocol.MchoseV9, new(0xff90, 1, 64, 64, 0, 0), "wdm-407", new(0xff21, 1, 2, 2, 16, 0))
            { ReviewedForAutomatic = true },
        new(0x3837, 0x6011, null, ["MCHOSE V9 Pro 2"], "MCHOSE V9 Pro 2", DeviceKind.Headset, LinkKind.Receiver,
            HidProtocol.MchoseMc, new(0xff07, 0x0222, 64, 64, 0, 3), "wdm-485") { ReviewedForAutomatic = true },
        Corsair(0x0a64, "VIRTUOSO XT", 2491), Corsair(0x0a73, "HS80 RGB", 904),
        Hecate(0xa00b, "HECATE G5 Max", 498),
        Hecate(0xa226, "HECATE G3 Max", 3423),
        Nova(0x12e0), Nova(0x12e5), Nova(0x225d)
    ];

    private static HidProfile N9(ushort pid, string suffix, int issue) => new(0x373b, pid, null,
        [$"ATK N9V2 {suffix} dongle"], $"ATK N9V2 {suffix}", DeviceKind.Headset, LinkKind.Receiver,
        HidProtocol.AtkN9, new(0xff90, 1, 64, 64, 0, 0), $"wdm-{issue}", new(0xff82, 1, 64, 64, 0, 0), Vendor.Atk);

    private static HidProfile Corsair(ushort pid, string name, int issue) => new(0x1b1c, pid, null,
        [$"CORSAIR {name} Wireless Gaming Receiver"], $"CORSAIR {name}", DeviceKind.Headset, LinkKind.Receiver,
        HidProtocol.BragiAudio, new(0xff42, 1, 64, 64, 0, 3), $"wdm-{issue}", new(0xff42, 2, 64, 0, 0, 3),
        Capabilities: Capability.Percent);

    private static HidProfile Hecate(ushort pid, string name, int issue) => new(0x35bb, pid, null,
        [name, name + "无线版"], name, DeviceKind.Headset, LinkKind.Receiver,
        HidProtocol.Hecate, new(0xff02, 2, 64, 64, 0, 3, DedicatedReport: 0xd0), $"wdm-{issue}");

    private static HidProfile Nova(ushort pid) => new(0x1038, pid, null,
        ["Arctis Nova Pro Wireless", "SteelSeries Arctis Nova Pro Wireless"], "SteelSeries Arctis Nova Pro Wireless",
        DeviceKind.Headset, LinkKind.Receiver, HidProtocol.NovaStation, new(0xffc0, 1, 64, 64, 1024, 4),
        pid switch { 0x12e5 => "wdm-1182", 0x225d => "wdm-347", _ => "nova-pro" }, new(0xff00, 1, 64, 64, 64, 4),
        Capabilities: Capability.Tier | Capability.Charging);

    internal static StatusRequest Request(HidProtocol protocol)
    {
        var query = new byte[64];
        byte[] prefix = protocol switch
        {
            HidProtocol.AtkN9 or HidProtocol.MHub or HidProtocol.MchoseV9 => [0x55, 0x65, 1],
            HidProtocol.MchoseMc => [0x55, 0xaa, 1, 0, 1, 0, 1, 0x0b],
            HidProtocol.BragiAudio => [2, 9, 2, 0x0f],
            HidProtocol.Hecate => [0xd0, 0x35, 0xbb, 1],
            HidProtocol.NovaStation => [6, 0xb0],
            _ => throw new DeviceException(Failure.Unsupported)
        };
        prefix.CopyTo(query, 0);
        if (protocol == HidProtocol.Hecate)
            return new(HidExchange.Output, query, 64, reply => HecateHeader(reply.Span)) { ExpectedReport = 0xd0 };
        if (protocol == HidProtocol.MchoseMc)
            return new(HidExchange.Output, query, 64, reply => McHeader(reply.Span));
        if (protocol == HidProtocol.BragiAudio)
            return new(HidExchange.Output, query, 64, reply => BragiHeader(reply.Span));
        return new(HidExchange.Output, query, query.Length, reply => reply.Length == 64 &&
            reply.Span.StartsWith(prefix.AsSpan(0, 2)) && !reply.Span.SequenceEqual(query));
    }

    internal static Observation Decode(HidProtocol protocol, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (data.Length != 64) return Observation.Fault(Failure.InvalidReport);
        if (protocol == HidProtocol.Hecate)
        {
            if (!HecateHeader(data)) return Observation.Fault(Failure.InvalidReport);
            if (data[5] == 0) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            if (data[5] != 1 || data[6] > 100) return Observation.Fault(Failure.InvalidReport);
            if (data[6] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
            ChargeState state = data[7] switch
            {
                0 => ChargeState.NotCharging, 1 => ChargeState.Charging, _ => ChargeState.Unknown
            };
            return Observation.Report(new Cell(Cell.Main, data[6], null, Origin.VendorHid, now, now, state));
        }
        if (protocol == HidProtocol.MchoseMc) return McStatus(data, now);
        if (protocol == HidProtocol.BragiAudio) return BragiLevel(data, now);
        if (protocol is HidProtocol.AtkN9 or HidProtocol.MHub or HidProtocol.MchoseV9)
            return BlkStatus(protocol, data, now, Origin.VendorHid);
        if (protocol == HidProtocol.NovaStation && data[0] == 6 && data[1] == 0xb0)
        {
            if (data[15] == 1) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            if (data[15] is not (2 or 8) || data[6] > 8) return Observation.Fault(Failure.InvalidReport);
            // The base reports eight steps. Do not turn its level into a precise percentage.
            var tier = data[6] switch
            {
                0 => BatteryTier.Empty, <= 2 => BatteryTier.Low, <= 5 => BatteryTier.Medium,
                <= 7 => BatteryTier.High, _ => BatteryTier.Full
            };
            var charge = data[15] == 2 ? ChargeState.Charging : ChargeState.NotCharging;
            return Observation.Report(new Cell(Cell.Main, null, tier, Origin.VendorHid, now, now, charge)
                { Steps = new(data[6], 8) });
        }
        return Observation.Fault(Failure.InvalidReport);
    }

    // Some FF90 headsets send the same status spontaneously as in a reply.
    // Only the reviewed MCHOSE identities are allowed to listen for it.
    internal static bool BlkPush(HidProtocol protocol, ReadOnlySpan<byte> data) =>
        data.Length == 64 && protocol is HidProtocol.MchoseV9 or HidProtocol.MchoseTurbo &&
        (protocol == HidProtocol.MchoseV9 && data[0] == 0x55 && data[1] == 0x0a ||
         BlkHeader(protocol, data));

    private static bool BlkHeader(HidProtocol protocol, ReadOnlySpan<byte> data) =>
        data.Length == 64 && data[0] == 0x55 && data[1] == 0x65 &&
        (data[3] == 0x1a || data[2] <= 100 && (data[3] is 2 or 3 or 4 ||
            // 55 65 01 00 is the query itself, even if a driver pads the tail differently.
            protocol == HidProtocol.MchoseV9 && data[3] == 0 && data[2] > 1));

    internal static Observation BlkStatus(HidProtocol protocol, ReadOnlySpan<byte> data, DateTimeOffset now,
        Origin origin)
    {
        if (origin == Origin.PassiveHid)
        {
            if (!BlkPush(protocol, data)) return Observation.Fault(Failure.InvalidReport);
        }
        else if (!BlkHeader(protocol, data)) return Observation.Fault(Failure.InvalidReport);
        // A sleeping receiver may still include the previous percentage.
        if (data[1] == 0x0a || data[3] == 0x1a) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        if (data[2] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charge = data[3] switch
        {
            2 => ChargeState.Discharging, 3 => ChargeState.Charging, 4 => ChargeState.Full,
            // V9 Pro firmware reports 00 even when running on battery. The level is
            // usable but that state is not evidence of a charge direction.
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, data[2], null, origin, now, now, charge));
    }

    private static bool HecateHeader(ReadOnlySpan<byte> data) => data.Length == 64 &&
        data.StartsWith((ReadOnlySpan<byte>)[0xd0, 0x35, 0xbb, 10, 0]);

    private static bool McHeader(ReadOnlySpan<byte> data) =>
        data.Length == 64 && data[0] == 0x55 && data[1] == 0xaa && data[2] == 1 &&
        data[3] <= 1 && data[4] == 3 && data[5] == 0 &&
        (data[6], data[7]) is (1, 0x0b) or (4, 0x22);

    internal static Observation McStatus(ReadOnlySpan<byte> data, DateTimeOffset now, Origin origin = Origin.VendorHid)
    {
        if (!McHeader(data)) return Observation.Fault(Failure.InvalidReport);
        byte check = 0;
        if (data[3] == 1)
            foreach (byte b in data[3..10]) check ^= b;
        if (check != data[10] || data[8] > 1) return Observation.Fault(Failure.InvalidReport);
        if (data[8] == 0) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        int level = data[9] & 0x7f;
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0 && origin == Origin.PassiveHid) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, level, null, origin, now, now,
            (data[9] & 0x80) == 0 ? ChargeState.NotCharging : ChargeState.Charging));
    }

    private static bool BragiHeader(ReadOnlySpan<byte> data) =>
        data.Length == 64 && data[0] == 1 && data[1] == 1 && data[2] == 2;

    private static Observation BragiLevel(ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!BragiHeader(data)) return Observation.Fault(Failure.InvalidReport);
        if (data[3] == 5) return Observation.Fault(Failure.Unsupported);
        if (data[3] != 0) return Observation.Fault(Failure.Unavailable);
        uint tenths = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (tenths > 1000) return Observation.Fault(Failure.InvalidReport);
        // The reply does not echo which property was requested. Do not interleave
        // power reads, and discard sub-percent replies including power-state codes.
        if (tenths < 10) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, (int)tenths / 10, null, Origin.VendorHid, now, null));
    }
}
