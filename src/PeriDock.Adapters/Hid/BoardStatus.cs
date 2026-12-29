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
            yield return new(0x320f, 0x5055, null, name switch
            {
                "VXE V87" => [name, "VXE V87 RGB"],
                "VGN V98 PRO" => ["VGN V98pro", name],
                _ => [name]
            }, name, DeviceKind.Keyboard, LinkKind.Cable, HidProtocol.VgnBoard, pipe, "vgn-1a",
                Reports: new(4, 4)) { ReviewedForAutomatic = true };
        }
        yield return new(0x320f, 0x5088, null, ["ATK V75X 2.4G Dongle"], "ATK V75X", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.CounterBoard, pipe, "atk-1a", Vendor: Vendor.Atk);
        yield return new(0x320f, 0x5055, null, ["ATK V75X"], "ATK V75X", DeviceKind.Keyboard,
            LinkKind.Cable, HidProtocol.CounterBoard, pipe, "atk-1a", Vendor: Vendor.Atk,
            Reports: new(4, 4)) { ReviewedForAutomatic = true };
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

    // 5055 is shared across brands. Lock the model and getter together so a
    // new product or a swapped tag policy cannot inherit automatic access.
    internal static bool ReviewedCable(HidProfile p) =>
        p is { Vid: 0x320f, Pid: 0x5055, Revision: null, Link: LinkKind.Cable, Kind: DeviceKind.Keyboard,
            Companion: null, StatusProduct: null, Reports: { Output: 4, Input: 4 } } &&
        p.Channel == new HidShape(0xff1c, 0x92, 64, 64, 0, 1) && p switch
        {
            { Protocol: HidProtocol.CounterBoard, Vendor: Vendor.Atk, Source: "atk-1a",
                Model: "ATK V75X", Products: ["ATK V75X"] } => true,
            { Protocol: HidProtocol.VgnBoard, Vendor: Vendor.Other, Source: "vgn-1a" } => p.Model switch
            {
                "VGN V98 PRO" => p.Products is ["VGN V98pro", "VGN V98 PRO"],
                "VXE V87" => p.Products is ["VXE V87", "VXE V87 RGB"],
                "VGN S99" or "VGN V98pro V2" or "VGN N75 PRO" or "VGN VXE75 V2" or "VGN VXE75" =>
                    p.Products is [var name] && name == p.Model,
                _ => false
            },
            _ => false
        };

    // The spaced V98 PRO spelling is a legacy manual alias on USB. Only the
    // receiver is documented with that spelling in the VGN HUB table.
    internal static bool AllowsSource(HidProfile p, Endpoint device) =>
        device is { Link: LinkKind.Usb or LinkKind.Cable, Key.Child: null, Key.Slot: null, ReceiverSlots: 0,
            Kind: DeviceKind.Keyboard or DeviceKind.Other } &&
        p.HasName(device.Name) && !device.Name.Equals("VGN V98 PRO", StringComparison.OrdinalIgnoreCase);

    // Check companion descriptors only. Never open the keyboard, media keys
    // or the V4 feature mailbox. A bootloader without a keyboard is ineligible.
    internal static bool IsolatedCable(HidInterface channel, IReadOnlyList<HidInterface> all)
    {
        bool v4 = channel is { Vid: 0x391d, Pid: 0x200b, Interface: 3, DedicatedReport: 9 };
        if (!v4 && channel is not { Vid: 0x320f, Pid: 0x5055, Interface: 1, DedicatedReport: 4 }) return false;
        if (string.IsNullOrWhiteSpace(channel.HandleKey) || channel.Revision is 0 or 0xffff) return false;
        if (all.Count > 8) return false;
        bool keyboard = false, feature = false, shortFeature = false;
        for (int i = 0; i < all.Count; i++)
        {
            var port = all[i];
            if (ReferenceEquals(port, channel)) continue;
            if (port.HandleKey == channel.HandleKey || string.IsNullOrWhiteSpace(port.HandleKey)) return false;
            for (int j = 0; j < i; j++)
                if (all[j].HandleKey == port.HandleKey) return false;
            if (port is { Page: 1, Usage: 6, InputLength: 9, OutputLength: 2 } &&
                port.Interface == (v4 ? 1 : 0) && (port.FeatureLength == 0 || !v4 && port.FeatureLength == 65))
            {
                if (keyboard) return false;
                keyboard = true;
                continue;
            }
            if (v4 && port is { Interface: 3, Page: 0xff00, Usage: 1, InputLength: 0, OutputLength: 0, FeatureLength: 64 })
            {
                if (feature) return false;
                feature = true;
                continue;
            }
            // V4 also exposes a short, separate feature collection on MI2.
            if (v4 && port is { Interface: 2, Page: 0xff00, Usage: 1, InputLength: 0, OutputLength: 0, FeatureLength: 6 })
            {
                if (shortFeature) return false;
                shortFeature = true;
                continue;
            }
            if (port is not { InputLength: > 0, OutputLength: 0, FeatureLength: 0 } ||
                (port.Page, port.Usage) is not ((1, 2 or 6 or 0x80) or (12, 1))) return false;
        }
        return keyboard && (!v4 || feature);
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
        // A sleeping receiver can report FF. On a direct cable it is only
        // a rejected command and must not make a present keyboard go offline.
        if (packet[3] == 0xff) return target.Link == LinkKind.Cable
            ? Observation.Fault(Failure.Unsupported) with { Stage = ReadStage.DeviceRejected }
            : Observation.Fault(Failure.Disconnected, LinkState.Offline);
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
                target.Collection.Pid == 0x5088 && level == 100 => ChargeState.Full,
            _ => ChargeState.Unknown
        };
        return Observation.Report(new Cell(Cell.Main, level, null, Origin.VendorHid, now,
            target.Link == LinkKind.Receiver ? null : now, charge, power));
    }
}
