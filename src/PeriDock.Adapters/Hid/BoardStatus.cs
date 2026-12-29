using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Different 0x1a getters coexist on otherwise identical keyboard receivers. There
// is no generic 320F fallback and no retries with a different manufacturer's tag.
internal static class BoardStatus
{
    private static int counter;

    internal static IEnumerable<HidProfile> Profiles()
    {
        HidShape pipe = new(0xff1c, 0x92, 64, 64, 0, 1);
        string[] vgn = ["VGN S99", "VGN V98pro V2", "VGN V98 PRO", "VGN N75 PRO",
            "VGN VXE75 V2", "VGN VXE75", "VXE V87"];
        foreach (string name in vgn)
        {
            yield return new(0x320f, 0x5088, null, [name + " 2.4G Dongle"], name, DeviceKind.Keyboard,
                LinkKind.Receiver, HidProtocol.VgnBoard, pipe, "vgn-1a");
            yield return new(0x320f, 0x5055, null, name == "VXE V87" ? [name, "VXE V87 RGB"] : [name],
                name, DeviceKind.Keyboard, LinkKind.Cable, HidProtocol.VgnBoard, pipe, "vgn-1a");
        }
        yield return new(0x320f, 0x5088, null, ["ATK V75X 2.4G Dongle"], "ATK V75X", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.CounterBoard, pipe, "atk-1a", Vendor: Vendor.Atk);
        yield return new(0x320f, 0x5055, null, ["ATK V75X"], "ATK V75X", DeviceKind.Keyboard,
            LinkKind.Cable, HidProtocol.CounterBoard, pipe, "atk-1a", Vendor: Vendor.Atk);
        yield return new(0x373b, 0x1012, null, ["ATK Z87 Dongle"], "ATK Z87", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.CounterBoard, pipe, "wdm-1194", Vendor: Vendor.Atk);
        yield return new(0x320f, 0x50c3, null, ["AJAZZ AK992", "AJAZZ AK992 Dongle"], "AJAZZ AK992",
            DeviceKind.Keyboard, LinkKind.Receiver, HidProtocol.CounterBoard, pipe, "ak992");
        yield return new(0x046a, 0x01e4, null, ["PIXIU75 Dongle"], "CHERRY PIXIU 75", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.CherryBoard, pipe, "wdm-2744", Capabilities: Capability.Percent | Capability.Power);
        yield return new(0x046a, 0x00ea, null, ["MX 3.0S Dongle"], "CHERRY MX 3.0S Wireless", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.CherryBoard, pipe with { SiblingBytes = 9 }, "cherry-3",
            Capabilities: Capability.Percent | Capability.Power);
        yield return new(0x046a, 0x01e0, null, ["MX 2.0S Pro Dongle"], "CHERRY MX 2.0S WL Pro",
            DeviceKind.Keyboard, LinkKind.Receiver, HidProtocol.CherryBoard2, pipe, "wdm-4358");
        yield return new(0x320f, 0x22a0, null, ["AULA-8K Dongle"], "AULA 8K", DeviceKind.Mouse,
            LinkKind.Receiver, HidProtocol.Aula8K, pipe, "wdm-2320", new(0xff02, 1, 0, 0, 21, 2));
        yield return new(0x320f, 0x22ba, null, ["AULA-V9Pro+"], "AULA V9 Pro+", DeviceKind.Mouse,
            LinkKind.Receiver, HidProtocol.Aula8K, pipe, "wdm-1420", new(0xff02, 1, 0, 0, 21, 2),
            Reports: new(4, 4)) { ReviewedForAutomatic = true };
    }

    // Only 22BA has corroborated direct 1A reads. Its own fresh mouse input
    // replaces a heartbeat which is not documented on every 22BA firmware.
    // 22A0 and manual trials retain the existing online-heartbeat gate.
    internal static StatusRequest AulaRequest(HidTarget target) =>
        target is { RespondingToInput: true, AutoReadCandidate: true, Protocol: HidProtocol.Aula8K,
            Collection: { Vid: 0x320f, Pid: 0x22ba, DedicatedReport: 4 } }
        ? Query(HidProtocol.Aula8K) with { ExpectedReport = 4 }
        : Request(HidProtocol.Aula8K);

    internal static StatusRequest Request(HidProtocol protocol)
    {
        if (protocol == HidProtocol.Aula8K)
            return new(HidExchange.Listen, [], 64, b => IsHeartbeat(b.Span))
            {
                FollowUp = b =>
                {
                    if (!IsHeartbeat(b.Span)) throw new DeviceException(Failure.InvalidReport);
                    if (b.Span[8] != 0xff) throw new DeviceException(Failure.Disconnected);
                    // No start, end, or wake command. Only a confirmed awake mouse is queried.
                    return Query(protocol);
                }
            };
        return Query(protocol);
    }

    private static bool IsHeartbeat(ReadOnlySpan<byte> b) => b.Length == 64 &&
        b.StartsWith((ReadOnlySpan<byte>)[4, 0xaa, 0, 0xaa, 0, 0, 0, 0]) && b[8] is 0 or 0xff;

    private static StatusRequest Query(HidProtocol protocol)
    {
        var q = new byte[64];
        q[0] = 4;
        q[3] = 0x1a;
        ushort tag = 0;
        switch (protocol)
        {
            case HidProtocol.CounterBoard:
                do { tag = unchecked((ushort)Interlocked.Increment(ref counter)); } while (tag == 0);
                break;
            case HidProtocol.CherryBoard:
                q[4] = 3;
                q[7] = 0x55;
                tag = 0x72;
                break;
            case HidProtocol.CherryBoard2:
                tag = 0x20;
                q[4] = 6;
                break;
            case HidProtocol.VgnBoard: q[4] = 6; break;
            case HidProtocol.Aula8K: break;
            default: throw new DeviceException(Failure.Unsupported);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(q.AsSpan(1), tag);
        return new(HidExchange.Output, q, q.Length, response =>
        {
            var p = response.Span;
            if (!ValidPrefix(protocol, p) || p.SequenceEqual(q)) return false;
            return protocol == HidProtocol.CherryBoard || BinaryPrimitives.ReadUInt16LittleEndian(p[1..]) == tag;
        });
    }

    private static bool ValidPrefix(HidProtocol protocol, ReadOnlySpan<byte> p)
    {
        if (p.Length != 64 || p[0] != 4 || p[3] is not (0x1a or 0xff) || p[5] != 0 || p[6] != 0) return false;
        int tag = BinaryPrimitives.ReadUInt16LittleEndian(p[1..]);
        return protocol switch
        {
            HidProtocol.CherryBoard => p[3] == 0x1a && p[4] == 3 && p[7] == 0,
            HidProtocol.CherryBoard2 => tag == 0x20 && p[4] == 6 && p[7] == 0,
            HidProtocol.VgnBoard => tag == 0 && p[4] == 6 && p[7] == 0,
            HidProtocol.CounterBoard => tag != 0 && p[4] == 0 && p[7] == 0,
            HidProtocol.Aula8K => tag == 0 && p[4] == 0 && p[7] == 0,
            _ => false
        };
    }

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> packet, DateTimeOffset now)
    {
        if (!ValidPrefix(target.Protocol, packet)) return Observation.Fault(Failure.InvalidReport);
        if (packet[3] == 0xff) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        int level = packet[8], state = packet[9];
        if (level > 100 || state > 2 || state == 2 && target is { Protocol: HidProtocol.Aula8K, Collection.Pid: 0x22ba })
            return Observation.Fault(Failure.InvalidReport);
        if (level == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        bool externalOnly = target.Protocol == HidProtocol.CherryBoard;
        var power = externalOnly ? state == 0 ? PowerSource.Battery : PowerSource.External : PowerSource.Unknown;
        var charge = externalOnly ? ChargeState.Unknown : state switch
        {
            0 => ChargeState.NotCharging,
            1 => ChargeState.Charging,
            2 when target.Protocol == HidProtocol.Aula8K && target.Collection.Pid == 0x22a0 => ChargeState.Full,
            2 when target.Protocol == HidProtocol.CounterBoard && target.Collection.Vid == 0x320f &&
                target.Collection.Pid is 0x5088 or 0x5055 && level == 100 => ChargeState.Full,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now,
            target.Link == LinkKind.Receiver ? null : now, charge, power));
    }
}
