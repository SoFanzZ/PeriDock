using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Shared 0x83 mouse mailbox. The ODM VID is also used for firmware loaders.
// Only normal-mode products with a known transport belong in this table.
internal static class DriverCore
{
    private static readonly ImmutableArray<string> Type33 =
        ["TYPE33ES", "TYPE33EL", "TYPE33EP", "TYPE33EVO", "TYPE33"];
    private static readonly ImmutableArray<string> Luna33 = ["Luna33-W", "Luna33-B", "LUNA33"];
    internal static readonly ImmutableArray<HidProfile> Profiles =
    [
        Mouse(0x0084, LinkKind.Receiver, "LunaFury TYPE33", Type33, "lunafury", Vendor.LunaFury),
        Mouse(0x0054, LinkKind.Cable, "LunaFury TYPE33", Type33, "lunafury", Vendor.LunaFury),
        Mouse(0x0033, LinkKind.Receiver, "LunaFury LUNA33", Luna33, "lunafury", Vendor.LunaFury),
        Mouse(0x0032, LinkKind.Cable, "LunaFury LUNA33", Luna33, "lunafury", Vendor.LunaFury),
        Mouse(0x0067, LinkKind.Receiver, "Vancer Akitsu Medium 3950", ["Vancer Akitsu Mouse"], "akitsu"),
        Mouse(0x0066, LinkKind.Cable, "Vancer Akitsu Medium 3950", ["Vancer Akitsu Mouse"], "akitsu"),
        Mouse(0x000a, LinkKind.Receiver, "Vancer Akitsu 3395", ["Vancer Akitsu Mouse"], "akitsu"),
        Mouse(0x0022, LinkKind.Receiver, "Attack Shark R6", ["R6 Mouse 2.4G"], "wdm-887"),
        Mouse(0x0047, LinkKind.Receiver, "Attack Shark R5 Ultra", ["R5 Ultra Mouse 2.4G"], "wdm-4028"),
        Mouse(0x0046, LinkKind.Cable, "Attack Shark R5 Ultra", ["R5 Ultra Mouse"], "r5-cable"),
        Mouse(0x006b, LinkKind.Receiver, "CRDRAKO KO-ONE 8K", ["CRDRAKO KO-ONE 8K RECEIVER"], "wdm-1268")
    ];

    private static HidProfile Mouse(ushort pid, LinkKind link, string model, ImmutableArray<string> products,
        string source, Vendor vendor = Vendor.Other) =>
        new(0x373e, pid, null, products, model, DeviceKind.Mouse, link, HidProtocol.DriverCore,
            new(0xffff, 0, 0, 0, 65, 2), source, Vendor: vendor)
            { ReviewedForAutomatic = true };

    internal static bool Reviewed(HidProfile profile) => Profiles.Contains(profile);

    internal static StatusRequest Request(HidTarget target)
    {
        var port = target.Collection;
        if (target.Kind != DeviceKind.Mouse ||
            port is not { Vid: 0x373e, Interface: 2, Page: 0xffff, Usage: 0, InputLength: 0,
                OutputLength: 0, FeatureLength: 65 } ||
            !Profiles.Any(p => p.Pid == port.Pid && p.Link == target.Link && p.Vendor == target.Vendor))
            throw new DeviceException(Failure.Unsupported);
        if (target.AutomaticRead && (!target.AutoReadCandidate ||
            target.Link == LinkKind.Receiver && !target.RespondingToInput))
            throw new DeviceException(Failure.PreviewDisabled);

        // LunaFury rewrites the radio address to 00 on USB. Akitsu targets
        // 02 even on the cable. Never try both addresses to find a reply.
        var data = new byte[65];
        data[3] = port.Pid is 0x0054 or 0x0032 ? (byte)0 : (byte)2;
        data[4] = 2;
        data[6] = 0x83;
        return new(HidExchange.Feature, data, 65, packet => Recognize(packet.Span))
        {
            FeatureLayout = new(0, 65),
            FeatureReadIntervalMs = 200,
            ProvisionalReply = packet => packet.Span[1] != 0xa1 || packet.Span[8] == 0
        };
    }

    // The address and reserved bytes are not consistently echoed. Match the
    // report ID, response type, result length and command, never a raw offset.
    private static bool Recognize(ReadOnlySpan<byte> frame) =>
        frame.Length == 65 && frame[0] == 0 && frame[1] is 0xa0 or 0xa1 or 0xa3 or 0xa4 &&
        frame[4] == 2 && frame[6] == 0x83;

    internal static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!Recognize(frame)) return Observation.Fault(Failure.InvalidReport);
        if (frame[1] == 0xa3) return Observation.Fault(Failure.Busy);
        if (frame[1] != 0xa1) return Observation.Fault(Failure.Disconnected, LinkState.NoResponse);
        if (frame[7] > 1 || frame[8] > 100) return Observation.Fault(Failure.InvalidReport);
        if (frame[8] == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, frame[8], null, Origin.VendorHid, now, now,
            frame[7] == 1 ? ChargeState.Charging : ChargeState.NotCharging));
    }
}
