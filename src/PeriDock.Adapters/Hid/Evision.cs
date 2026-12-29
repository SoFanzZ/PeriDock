using System.Buffers.Binary;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

/// <summary>Dedicated X1 Ultimate transport. No generic VID-wide fallback.</summary>
public static class Evision
{
    private static int sequence;

    // Only the wired X1 power report is eligible. No pairing report (09),
    // NearLink fallback (05) or alternate vendor interface.
    internal static bool ReviewedCable(HidProfile profile) =>
        profile is { Vid: 0x373b, Pid: 0x108b, Revision: null, Kind: DeviceKind.Mouse, Link: LinkKind.Cable,
            Protocol: HidProtocol.Evision, Model: "ATK X1 Ultimate", Vendor: Vendor.Atk, Source: "x1",
            Products: ["ATK X1 ULTIMATE", "X1 ULTIMATE", "ATK X1", "X1"],
            Companion: null, SecondRole: null, StatusProduct: null, Slots: 0, Reports: { Output: 4, Input: 4 } } &&
        profile.Capabilities == (Capability.Percent | Capability.Charging) &&
        profile.Channel == new HidShape(0xffb2, 1, 64, 64, null);

    private static byte Report(LinkKind link) => link switch
    {
        LinkKind.NearLink => 5, LinkKind.Cable => 4, _ => throw new DeviceException(Failure.Unsupported)
    };

    public static StatusRequest Request(LinkKind link)
    {
        ushort code;
        do { code = unchecked((ushort)Interlocked.Increment(ref sequence)); } while (code == 0);
        var bytes = new byte[64];
        bytes[0] = Report(link);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(1), code);
        bytes[3] = 0x1a;
        return new(HidExchange.Output, bytes, 64, reply =>
            reply.Length == 64 && reply.Span[0] == Report(link) && reply.Span[3] == 0x1a &&
            BinaryPrimitives.ReadUInt16LittleEndian(reply.Span[1..]) == code && !IsQueryBody(reply.Span));
    }

    // A driver may change padding when echoing the request. Require evidence
    // in the actual power fields. A charging zero is still a valid reading.
    private static bool IsQueryBody(ReadOnlySpan<byte> frame) => frame[8] == 0 && frame[9] == 0;

    public static Observation Decode(ReadOnlySpan<byte> frame, LinkKind link, DateTimeOffset now)
    {
        if (frame.Length != 64 || frame[0] != Report(link) || frame[3] != 0x1a || frame[8] > 100 || frame[9] > 1)
            return Observation.Fault(Failure.InvalidReport);
        if (IsQueryBody(frame))
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charging = frame[9] == 1 ? ChargeState.Charging : ChargeState.NotCharging;
        return Observation.Report(new Cell(Cell.Main, frame[8], null, Origin.VendorHid, now, now, charging));
    }
}
