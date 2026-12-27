using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static class Flydigi
{
    private const ushort Vader5 = 0x2401, Apex5 = 0x2501, Apex6 = 0x2502;

    // Direct USB can use the very same product ID. Require the radio's
    // additional FFEE descriptor and confirm mode 2 inside each heartbeat.
    internal static HidProfile[] Profiles() =>
    [
        new(0x37d7, Apex5, null, ["Flydigi APEX5 Wireless"],
            "飞智 APEX 5", DeviceKind.Gamepad, LinkKind.Receiver, HidProtocol.Flydigi,
            new(0xffa0, 1, 32, 32, 0, 2), "wdm-950", new(0xffee, 1, 0, 13, 0, 2),
            Capabilities: Capability.Tier | Capability.Charging, Reports: new(3, 4)),
        Unnumbered(Vader5, "Flydigi Vader 5 Pro", "飞智 黑武士 5 Pro", 1, 1356),
        Unnumbered(Apex6, "Flydigi APEX 6", "飞智 APEX 6", 2, 1347)
    ];

    private static HidProfile Unnumbered(ushort pid, string product, string label, int mi, int source) =>
        new(0x37d7, pid, null, [product], label, DeviceKind.Gamepad, LinkKind.Receiver, HidProtocol.Flydigi,
            new(0xffa0, 1, 33, 33, 0, mi, AlternateInterface: pid == Vader5 ? 2 : null),
            $"wdm-{source}", new(0xffee, 0, 64, 64, 64, 3),
            Capabilities: Capability.Tier | Capability.Charging, Reports: new(0, 0));

    internal static StatusRequest Request(ushort pid)
    {
        if (pid is not (Apex5 or Apex6 or Vader5)) throw new DeviceException(Failure.Unsupported);
        var frame = new byte[pid == Apex5 ? 32 : 33];
        ReadOnlySpan<byte> header = pid == Apex5 ? [3, 0x5a, 0xa5, 1, 2, 3] : [0, 0x5a, 0xa5, 1, 2, 0];
        header.CopyTo(frame);
        return new(HidExchange.Output, frame, frame.Length, data => IsHeartbeat(pid, data.Span));
    }

    private static bool IsHeartbeat(ushort pid, ReadOnlySpan<byte> data)
    {
        if (data.Length != (pid == Apex5 ? 32 : 33) || data[0] != (pid == Apex5 ? 4 : 0) ||
            data is not [_, 0x5a, 0xa5, 1, 1, 0, _, 2, ..]) return false;
        return pid switch
        {
            Apex5 => data[6] is 128 or 129 or 133 or 134 or 135,
            Apex6 => data[6] is 149 or 150 or 152,
            Vader5 => data[6] == 130,
            _ => false
        };
    }

    internal static Observation Decode(ushort pid, ReadOnlySpan<byte> data, DateTimeOffset now)
    {
        if (!IsHeartbeat(pid, data)) return Observation.Fault(Failure.InvalidReport);
        // A charging code replaces the step. The low nibble alone is not a
        // reliable level, nor is the unrelated 0x28 later in some reports.
        int maximum = pid == Apex6 ? 10 : 5;
        int state = data[12] >> 4, level = data[12] & 15;
        if (level > maximum || state > 2 || state == 2 && level != maximum)
            return Observation.Fault(Failure.InvalidReport);
        if (state == 1)
            return Observation.Report(new Cell(Cell.Main, null, null, Origin.VendorHid, now, now,
                ChargeState.Charging) { ChargeOnly = true });
        var tier = level == 0 ? BatteryTier.Empty : level == maximum ? BatteryTier.Full :
            level * 3 <= maximum ? BatteryTier.Low : level * 3 <= maximum * 2 ? BatteryTier.Medium : BatteryTier.High;
        return Observation.Report(new Cell(Cell.Main, null, tier, Origin.VendorHid, now, now,
            state == 2 ? ChargeState.Full : ChargeState.NotCharging) { Steps = new(level, maximum) });
    }
}
