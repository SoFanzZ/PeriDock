using System.Buffers.Binary;
using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// 64-byte numbered reports on FFC1 only. The raw keyboard and 008C collections
// are not interchangeable with this channel, even on the same receiver.
internal static class Keychron
{
    internal static HidProfile[] Profiles() =>
    [
        Mouse(0x3434, 0xd028, ["Keychron Ultra-Link 8K", "Keychron M6 8K", "Keychron M4 8K",
            "Keychron M5", "Keychron M5 Wireless Ergonomic Mouse"], "Keychron Ultra-Link 8K", 4, 3, 1611)
            with { ReviewedForAutomatic = true },
        Mouse(0x3434, 0xd026, ["Keychron Link-KM", "Keychron M6"], "Keychron Link-KM", 1, 1, 1229),
        Mouse(0x3434, 0xd05a, ["Keychron TurboLink 8K", "Keychron G6 HE"], "Keychron TurboLink 8K", 1, 2, 420),
        Mouse(0x362d, 0xd028, ["Ultra-Link 8K"], "SKN Ultra-Link 8K", 4, 3, 2842),
        Mouse(0x362d, 0xd107, ["Wireless Link-KM", "JZM5 mouse"], "SKN Link-KM", 1, 1, 5000),
        Mouse(0x3434, 0xd048, ["Keychron M5 8K"], "Keychron M5 8K", 4, 3, 2498, wired: true),
        Mouse(0x3434, 0xd09d, ["Keychron G6 HE 8K"], "Keychron G6 HE 8K", 2, 3, 1555, wired: true)
    ];

    private static HidProfile Mouse(ushort vendor, ushort pid, ImmutableArray<string> names, string model,
        int channel, int sibling, int issue, bool wired = false) =>
        new(vendor, pid, null, names, model, DeviceKind.Mouse, wired ? LinkKind.Cable : LinkKind.Receiver,
            HidProtocol.Keychron8K, new(0xffc1, 1, 64, 64, 0, channel), $"wdm-{issue}",
            new(0x008c, 1, 33, 33, 0, sibling));

    internal static StatusRequest Request(HidTarget device)
    {
        if (device.Link == LinkKind.Cable) return Power();
        var slots = new byte[64];
        slots[0] = 0xb5;
        slots[1] = 3;
        return new StatusRequest(HidExchange.Output, slots, 64, data => Header(data.Span, 0xb6, 3))
        {
            FollowUp = data => Resolve(device.Collection, data.Span)
        };
    }

    private static StatusRequest Resolve(HidInterface receiver, ReadOnlySpan<byte> data)
    {
        if (!Header(data, 0xb6, 3)) throw new DeviceException(Failure.InvalidReport);
        // The power reply has no slot address. Do not guess when more than one slot is live.
        bool found = false;
        for (int i = 3; i <= 13; i += 5)
        {
            if (data[i + 4] == 0) continue;
            if (data[i + 4] != 1) throw new DeviceException(Failure.InvalidReport);
            ushort vid = BinaryPrimitives.ReadUInt16LittleEndian(data[i..]);
            ushort pid = BinaryPrimitives.ReadUInt16LittleEndian(data[(i + 2)..]);
            if (found || vid != receiver.Vid && vid != 0x3434 || !MouseProduct(receiver.Pid, pid))
                throw new DeviceException(Failure.Unsupported);
            found = true;
        }
        return found ? Power() : throw new DeviceException(Failure.Disconnected);
    }

    private static bool MouseProduct(ushort receiver, ushort pid) => receiver switch
    {
        0xd026 => pid is 0xd060 or 0xd062 or 0xd064,
        // A child PID denotes a model, never a unique physical identity.
        0xd028 or 0xd05a or 0xd107 => pid is 0xd048 or 0xd049 or >= 0xd050 and <= 0xd056 or
            0xd060 or 0xd062 or 0xd064 or 0xd09d,
        _ => false
    };

    // Also used by VGN KC2. Never send a Keychron slot query to those receivers.
    internal static StatusRequest Power()
    {
        var packet = new byte[64];
        packet[0] = 0xb3;
        packet[1] = 6;
        return new(HidExchange.Output, packet, 64, data => Header(data.Span, 0xb4, 6));
    }

    private static bool Header(ReadOnlySpan<byte> report, byte id, byte command) =>
        report.Length == 64 && report[0] == id && report[1] == command;

    internal static Observation Decode(ReadOnlySpan<byte> report, DateTimeOffset now, bool reportsCharge = true)
    {
        if (!Header(report, 0xb4, 6)) return Observation.Fault(Failure.InvalidReport);
        int level = report[20] & 0x7f;
        if (level > 100) return Observation.Fault(Failure.InvalidReport);
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charge = !reportsCharge ? ChargeState.Unknown :
            (report[20] & 0x80) == 0 ? ChargeState.Discharging : ChargeState.Charging;
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now, now, charge));
    }
}
