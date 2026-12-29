using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

/// <summary>The Maya X unnumbered feature report includes a leading zero on Windows.</summary>
public static class Aurora
{
    internal static bool ReviewedCable(HidProfile profile) =>
        profile is { Revision: null, Kind: DeviceKind.Mouse, Link: LinkKind.Cable, Protocol: HidProtocol.Aurora,
            Companion: null, SecondRole: null, Reports: null, Slots: 0, StatusProduct: null } &&
        profile.Channel == new HidShape(0xffff, 0, 0, 0, 65, 2) &&
        profile.Capabilities == (Capability.Percent | Capability.Charging) && profile is
            ({ Vid: 0x373e, Pid: 0x001c, Products: ["LAMZU MAYA X"], Model: "LAMZU Maya X",
                Vendor: Vendor.Lamzu, Source: "aurora" } or
             { Vid: 0x36a7, Pid: 0xa871, Products: ["WLMOUSE BEAST X PRO"], Model: "WLmouse Beast X Pro",
                Vendor: Vendor.Other, Source: "wdm-469" });

    // Only this cable has evidence for an additional success status (A2).
    private static bool BeastCable(HidTarget target) =>
        target is { Link: LinkKind.Cable, Collection: { Vid: 0x36a7, Pid: 0xa871 } };

    public static StatusRequest Request() => Request(false);

    internal static StatusRequest Request(HidTarget target)
    {
        var request = Request(BeastCable(target));
        if (!target.AutomaticRead) return request;
        if (!target.AutoReadCandidate || target.Link != LinkKind.Cable) throw new DeviceException(Failure.Unsupported);
        return request with { FeatureLayout = new(0, 65) };
    }

    private static StatusRequest Request(bool beast)
    {
        var bytes = new byte[65];
        bytes[3] = 2; // mouse
        bytes[4] = 2; // two result bytes
        bytes[6] = 0x83;
        return new(HidExchange.Feature, bytes, 65, packet => Recognize(packet.Span, beast));
    }

    private static bool Recognize(ReadOnlySpan<byte> frame, bool beast) =>
        frame.Length == 65 && frame[0] == 0 && (frame[1] is 0xA1 or 0xA4 or 0x02 || beast && frame[1] == 0xA2) &&
        frame[2] == 0 && frame[3] == 2 && frame[4] == 2 && frame[5] == 0 && frame[6] == 0x83;

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> frame, DateTimeOffset now) =>
        Decode(frame, now, target.Link, BeastCable(target));

    public static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now, LinkKind link = LinkKind.Cable) =>
        Decode(frame, now, link, false);

    private static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now, LinkKind link, bool beast)
    {
        if (!Recognize(frame, beast)) return Observation.Fault(Failure.InvalidReport);
        if (frame[1] is not (0xA1 or 0xA2)) return Observation.Fault(Failure.Disconnected, LinkState.NoResponse);
        if (frame[7] > 1 || frame[8] > 100) return Observation.Fault(Failure.InvalidReport);
        if (link == LinkKind.Receiver && frame[8] == 0 && frame[7] == 0)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        var charging = frame[7] == 1 ? ChargeState.Charging : ChargeState.NotCharging;
        return Observation.Report(new Cell(Cell.Main, frame[8], null, Origin.VendorHid, now, now, charging));
    }
}
