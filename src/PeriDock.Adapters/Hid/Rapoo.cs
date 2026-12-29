using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Only listen on the vendor status collection. See docs/passive-beta9.md
// for the different generations of FF00:0002 and the link/status semantics.
internal static class Rapoo
{
    private readonly record struct Pair(ushort Receiver, ushort Cable, string Model);
    private static readonly Pair[] Vt =
    [
        new(0x1410, 0x4610, "VT0"),
        new(0x14a1, 0x46a1, "VT0 Air MAX"),
        new(0x1420, 0x4620, "VT0 MAX"),
        new(0x144a, 0x464a, "VT0 MAX MASTER"),
        new(0x1415, 0x4615, "VT1"),
        new(0x1444, 0x4644, "VT1 MAX"),
        new(0x1b0a, 0x4b0a, "VT1S MAX V2"),
        new(0x146a, 0x466a, "VT1S V2"),
        new(0x1422, 0x4622, "VT2"),
        new(0x1b12, 0x4b12, "VT2 Air MAX V2"),
        new(0x1423, 0x4623, "VT2 MAX"),
        new(0x1475, 0x4675, "VT2 MAX MASTER V2"),
        new(0x1b09, 0x4b09, "VT2 MAX V2"),
        new(0x1b20, 0x4b20, "VT2 RT V2"),
        new(0x1468, 0x4668, "VT2 V2"),
        new(0x14a4, 0x46a4, "VT2K MAX"),
        new(0x1b13, 0x4b13, "VT2S Air MAX V2"),
        new(0x1476, 0x4676, "VT2S MAX MASTER V2"),
        new(0x1b04, 0x4b04, "VT2S MAX V2"),
        new(0x145d, 0x465d, "VT2S V2"),
        new(0x1412, 0x4612, "VT3"),
        new(0x1b0c, 0x4b0c, "VT3 Air MAX V2"),
        new(0x1417, 0x4617, "VT3 MAX"),
        new(0x146d, 0x466d, "VT3 MAX MASTER V2"),
        new(0x1b06, 0x4b06, "VT3 MAX V2"),
        new(0x14a5, 0x46a5, "VT3 PRO V2"),
        new(0x1462, 0x4662, "VT3 V2"),
        new(0x1411, 0x4611, "VT3S"),
        new(0x1b0d, 0x4b0d, "VT3S Air MAX V2"),
        new(0x14a2, 0x46a2, "VT3S Air Max"),
        new(0x1421, 0x4621, "VT3S MAX"),
        new(0x144b, 0x464b, "VT3S MAX MASTER"),
        new(0x146e, 0x466e, "VT3S MAX MASTER V2"),
        new(0x1b07, 0x4b07, "VT3S MAX V2"),
        new(0x14a6, 0x46a6, "VT3S PRO V2"),
        new(0x1464, 0x4664, "VT3S V2"),
        new(0x1b14, 0x4b14, "VT4 Air MAX V2"),
        new(0x1477, 0x4677, "VT4 MAX MASTER V2"),
        new(0x1b03, 0x4b03, "VT4 MAX V2"),
        new(0x145b, 0x465b, "VT4 V2"),
        new(0x1451, 0x4651, "VT6"),
        new(0x1452, 0x4652, "VT6 MAX"),
        new(0x1413, 0x4613, "VT7"),
        new(0x1b0e, 0x4b0e, "VT7 Air MAX V2"),
        new(0x1416, 0x4616, "VT7 MAX"),
        new(0x1470, 0x4670, "VT7 MAX MASTER V2"),
        new(0x1b05, 0x4b05, "VT7 MAX V2"),
        new(0x14a7, 0x46a7, "VT7 PRO V2"),
        new(0x1460, 0x4660, "VT7 V2"),
        new(0x1b0f, 0x4b0f, "VT7S Air MAX V2"),
        new(0x1471, 0x4671, "VT7S MAX MASTER V2"),
        new(0x1b02, 0x4b02, "VT7S MAX V2"),
        new(0x14a8, 0x46a8, "VT7S PRO V2"),
        new(0x1459, 0x4659, "VT7S V2"),
        new(0x1b15, 0x4b15, "VT8 Air MAX V2"),
        new(0x1478, 0x4678, "VT8 MAX MASTER V2"),
        new(0x1b0b, 0x4b0b, "VT8 MAX V2"),
        new(0x146c, 0x466c, "VT8 V2"),
        new(0x1414, 0x4614, "VT9"),
        new(0x1b10, 0x4b10, "VT9 Air MAX V2"),
        new(0x1418, 0x4618, "VT9 MAX"),
        new(0x1473, 0x4673, "VT9 MAX MASTER V2"),
        new(0x1b08, 0x4b08, "VT9 MAX V2"),
        new(0x14a9, 0x46a9, "VT9 PRO V2"),
        new(0x1466, 0x4666, "VT9 V2"),
        new(0x1b11, 0x4b11, "VT9S Air MAX V2"),
        new(0x1474, 0x4674, "VT9S MAX MASTER V2"),
        new(0x1b01, 0x4b01, "VT9S MAX V2"),
        new(0x14aa, 0x46aa, "VT9S PRO V2"),
        new(0x1453, 0x4653, "VT9S V2"),
    ];

    internal static IEnumerable<HidProfile> Profiles()
    {
        foreach (var pair in Vt)
        {
            yield return Profile(pair, pair.Receiver, LinkKind.Receiver);
            yield return Profile(pair, pair.Cable, LinkKind.Cable);
        }
    }

    private static HidProfile Profile(Pair pair, ushort pid, LinkKind link) => new(0x24ae, pid, null,
        ["Rapoo Gaming Device", "Rapoo " + pair.Model], "Rapoo " + pair.Model, DeviceKind.Mouse, link,
        HidProtocol.RapooVt, pair.Receiver == 0x1464 ? new(0xff00, 2, 19, 19, 0, 1) : new(0xff00, 2, 19, null, null),
        "rapoo-vt", StatusProduct: pair.Cable)
        { ReviewedForAutomatic = true };

    internal static bool Mt760Status(HidInterface port) =>
        port is { Vid: 0x24ae, Pid: 0x1870, Interface: 1, Page: 0xff00, Usage: 2,
            InputLength: 7, OutputLength: 7, FeatureLength: 0, DedicatedReport: null or 0xbb, DirectionalReports: null };

    // The unnamed receiver is distinguishable by the complete composite
    // layout. Only the BB collection may be opened and only for reading.
    internal static bool Mt760Layout(HidInterface[] ports)
    {
        if (ports.Length != 7 || ports[0] is not { Vid: 0x24ae, Pid: 0x1870 }) return false;
        int seen = 0;
        foreach (var p in ports)
            seen |= (p.Interface, p.Page, p.Usage, p.InputLength, p.OutputLength, p.FeatureLength) switch
            {
                (0, 1, 2, 8, 0, 0) => 1,
                (1, 1, 6, 9, 2, 0) => 2,
                (1, 1, 0x80, 2, 0, 0) => 4,
                (1, 0x0c, 1, 3, 0, 0) => 8,
                (1, 0xff00, 0x0e, 32, 32, 0) => 16,
                (2, 0xff01, 0, 29, 29, 29) => 32,
                _ => Mt760Status(p) ? 64 : 0
            };
        return seen == 127;
    }

    // Do not select a short sibling if a second FF00:0002 exists. Sixteen
    // bytes still carry the body PID. The 13-byte layouts have no such field.
    internal static HidInterface? ShortChannel(HidProfile profile, IReadOnlyList<HidInterface> ports)
    {
        if (profile.Vid != 0x24ae || profile.Pid is 0x1464 or 0x4664) return null;
        var port = new HidShape(0xff00, 2, null, null, 0, 1).Select(ports, out bool ambiguous);
        return !ambiguous && port != null && IsShort(port) ? port : null;
    }

    private static bool IsShort(HidInterface port) =>
        port is { Vid: 0x24ae, Page: 0xff00, Usage: 2, Interface: 1, FeatureLength: 0,
            DedicatedReport: null or 7 } &&
        port.InputLength == port.OutputLength && port.Pid is not (0x1464 or 0x4664) &&
        (port.InputLength == 16 || port.InputLength == 13 && port.Pid is 0x1413 or 0x4613 or 0x1417 or 0x1423 or 0x4616);

    internal static StatusRequest Listen(HidTarget? target = null)
    {
        int length = target?.Collection.InputLength ?? 19;
        if (length != 19 && !IsShort(target!.Collection)) throw new DeviceException(Failure.Unsupported);
        return new(HidExchange.Listen, [], length, packet => packet.Length == length && packet.Span[0] == 7);
    }

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> packet, DateTimeOffset now)
    {
        var port = target.Collection;
        if (packet.Length != port.InputLength || packet.Length != 19 && !IsShort(port) ||
            packet[0] != 7 || target.StatusProduct is not ushort body ||
            packet.Length >= 15 && BinaryPrimitives.ReadUInt16LittleEndian(packet[13..]) != body)
            return Observation.Fault(Failure.InvalidReport);
        bool receiver = target.Link == LinkKind.Receiver;
        bool shortVt7 = packet.Length == 13 && port.Pid is 0x1413 or 0x4613;
        bool modeMatches = shortVt7 ? (packet[1] >> 4) == (receiver ? 2 : 1) :
            (packet[1] & 15) == (receiver ? 0 : 2);
        if (!modeMatches || receiver && packet.Length == 19 && (packet[18] & 0x80) == 0)
            return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        if (packet[7] > 3 || packet[8] > 100) return Observation.Fault(Failure.InvalidReport);
        bool charging = packet[7] is 2 or 3;
        // Firmware may send an unmeasured zero, or a constant charging/1% if switched off on the cable.
        if (packet[8] == 0 || (shortVt7 || !receiver && charging) && packet[8] == 1)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        // Two confirmed receiver firmwares use 00 for a valid discharging
        // measurement. Elsewhere preserve a valid level only with both body
        // and RF evidence, without claiming to know the charging direction.
        if (packet[7] == 0 && !shortVt7 && (!receiver || packet.Length != 19))
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charge = charging ? ChargeState.Charging :
            packet[7] == 0 && !shortVt7 && port.Pid is not (0x1417 or 0x1421) ? ChargeState.Unknown : ChargeState.Discharging;
        return Observation.Report(new Cell(Cell.Main, packet[8], null, Origin.PassiveHid, now,
            receiver ? now : null, charge));
    }
}
