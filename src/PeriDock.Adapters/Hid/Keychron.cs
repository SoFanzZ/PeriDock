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
        Mouse(0x3434, 0xd048, ["Keychron M5 8K"], "Keychron M5 8K", 4, 3, 2498, wired: true)
            with { Reports = new(0xb3, 0xb4), ReviewedForAutomatic = true },
        Mouse(0x3434, 0xd09d, ["Keychron G6 HE 8K"], "Keychron G6 HE 8K", 2, 3, 1555, wired: true)
    ];

    private static HidProfile Mouse(ushort vendor, ushort pid, ImmutableArray<string> names, string model,
        int channel, int sibling, int issue, bool wired = false) =>
        new(vendor, pid, null, names, model, DeviceKind.Mouse, wired ? LinkKind.Cable : LinkKind.Receiver,
            HidProtocol.Keychron8K, new(0xffc1, 1, 64, 64, 0, channel), $"wdm-{issue}",
            new(0x008c, 1, 33, 33, 0, sibling));

    // Only the direct M5 has a documented single USB status request. G6
    // reports a similar layout, but has no independent cable confirmation.
    internal static bool ReviewedCable(HidProfile p) =>
        p is { Vid: 0x3434, Pid: 0xd048, Revision: null, Link: LinkKind.Cable, Kind: DeviceKind.Mouse,
            Protocol: HidProtocol.Keychron8K, Products: ["Keychron M5 8K"], Model: "Keychron M5 8K",
            Source: "wdm-2498", StatusProduct: null, Reports: { Output: 0xb3, Input: 0xb4 } } &&
        p.Channel == new HidShape(0xffc1, 1, 64, 64, 0, 4) && p.Companion == new HidShape(0x008c, 1, 33, 33, 0, 3);

    // Require the M5 pointer in addition to the 008C companion. A receiver
    // command channel (B5/B6), a shared mailbox or a second pointer vetoes it.
    internal static bool IsolatedCable(HidInterface channel, IReadOnlyList<HidInterface> all)
    {
        if (channel is not { Interface: 4, DedicatedReport: null, DirectionalReports: { Output: 0xb3, Input: 0xb4 } }
            || string.IsNullOrWhiteSpace(channel.HandleKey) || channel.Revision is 0 or 0xffff || all.Count > 7) return false;
        int seen = 0;
        for (int i = 0; i < all.Count; i++)
        {
            var port = all[i];
            if (ReferenceEquals(port, channel)) continue;
            if (port.HandleKey == channel.HandleKey || string.IsNullOrWhiteSpace(port.HandleKey)) return false;
            for (int j = 0; j < i; j++)
                if (all[j].HandleKey == port.HandleKey) return false;
            // #2498: allow only the observed auxiliary collections. The
            // configuration and feature endpoints on MI2 stay unopened.
            int role = (port.Interface, port.Page, port.Usage, port.InputLength, port.OutputLength, port.FeatureLength) switch
            {
                (0, 1, 2, 8, 0, 0) => 1,
                (3, 0x008c, 1, 33, 33, 0) => 2,
                (1, 1, 6, 8, 2, 0) => 4,
                (1, 12, 1, 3, 0, 0) => 8,
                (2, 0xff02, 1, 0, 0, 21) => 16,
                (2, 0xff0b, 0x0104, 61, 61, 61) => 32,
                _ => 0
            };
            if (role == 0 || (seen & role) != 0) return false;
            seen |= role;
        }
        return (seen & 3) == 3;
    }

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
