using System.Collections.Frozen;
using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Shared mouse mailbox. The ODM VID is also used for firmware loaders.
// Only normal-mode products with a known transport belong in this table.
internal static class DriverCore
{
    private static readonly ImmutableArray<string> Type33 =
        ["TYPE33ES", "TYPE33EL", "TYPE33EP", "TYPE33EVO", "TYPE33"];
    private static readonly ImmutableArray<string> Luna33 = ["Luna33-W", "Luna33-B", "LUNA33"];
    private static readonly ImmutableArray<HidProfile> Exact =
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

    private enum Format { Page83, Page83WithA2, MchoseA5, GWolves8F }
    private readonly record struct Mapping(HidProfile Profile, Format Format);
    private static readonly FrozenDictionary<(ushort Vid, ushort Pid), Mapping> Catalogue;
    internal static readonly ImmutableArray<HidProfile> Profiles;

    static DriverCore()
    {
        var entries = new List<Mapping>();
        foreach (var profile in Exact) entries.Add(new(profile, Format.Page83));

        // Products contains a display example. Family matching also requires
        // a dedicated feature mailbox and a unique mouse on this USB device.
        void Add(ushort vid, string model, ReadOnlySpan<ushort> cables, ReadOnlySpan<ushort> receivers,
            bool legacy = false, LinkKind receiver = LinkKind.Receiver, string source = "drivercore-family")
        {
            void AddPort(ushort pid, LinkKind link)
            {
                var vendor = vid == 0x37b0 || model.StartsWith("LAMZU ", StringComparison.Ordinal)
                    ? Vendor.Lamzu : Vendor.Other;
                HidShape channel = link == LinkKind.NearLink ? new(0xffa0, 2, 0, 0, 65) : new(0xffff, 0, 0, 0, 65);
                var profile = new HidProfile(vid, pid, null, [model], model, DeviceKind.Mouse, link,
                    HidProtocol.DriverCore, channel, source, Vendor: vendor)
                    { ReviewedForAutomatic = true, FamilyMatch = true };
                var format = (vid, pid) switch
                {
                    (0x33e4, _) when legacy => Format.GWolves8F,
                    (0x33e4 or 0x36a7 or 0x3770, _) => Format.Page83WithA2,
                    (0x2023, 0xf013 or 0xf015 or 0xf017 or 0xf018 or 0xf019) => Format.MchoseA5,
                    _ => Format.Page83
                };
                entries.Add(new(profile, format));
            }
            foreach (var pid in cables) AddPort(pid, LinkKind.Cable);
            foreach (var pid in receivers) AddPort(pid, receiver);
        }

        // VID is part of the key. In particular 37B0:0054 is a receiver,
        // while 373E:0054 is a TYPE33 cable addressed as device 00.
        Add(0x37b0, "LAMZU Aurora 8K Receiver", [], [0x0001]);
        Add(0x37b0, "LAMZU Aurora 1K Receiver", [], [0x0003]);
        Add(0x37b0, "LAMZU Tachi", [0x0005], [0x000b, 0x000c]);
        Add(0x37b0, "LAMZU Paro Aurora", [0x0007], [0x000d, 0x000e]);
        Add(0x37b0, "LAMZU Inca", [0x0009], [0x000f, 0x0010]);
        Add(0x37b0, "LAMZU Maya", [0x0011, 0x003c, 0x0050], [0x0013]); // 0015 belongs to Aurora
        Add(0x37b0, "LAMZU Thorn", [0x0017], [0x0019, 0x001b]);
        Add(0x37b0, "LAMZU Tachi Lite", [0x001c], [0x001e]);
        Add(0x37b0, "LAMZU Maya X V2", [0x001f], []);
        Add(0x37b0, "LAMZU Thorn V2", [0x0021, 0x0030, 0x0040], [0x0023, 0x0032]);
        Add(0x37b0, "LAMZU Atlantis OG Champion", [0x0025], [0x0027]);
        Add(0x37b0, "LAMZU Atlantis Mini", [0x0028, 0x003e], [0x002a, 0x002b, 0x003f]);
        Add(0x37b0, "LAMZU Maya M", [0x002c, 0x0052], []);
        Add(0x37b0, "LAMZU 8K Receiver V2", [], [0x002e]);
        Add(0x37b0, "LAMZU DM198", [0x0034], []);
        Add(0x37b0, "LAMZU Aurora 54H20 Receiver", [], [0x0036]);
        Add(0x37b0, "LAMZU DM198 OP", [0x0038], []);
        Add(0x37b0, "LAMZU Maya X", [0x003a, 0x0044], [0x003b]);
        Add(0x37b0, "LAMZU Orcus", [0x0042], []);
        Add(0x37b0, "LAMZU Mini", [0x0046], []);
        Add(0x37b0, "LAMZU LM20 8K Receiver", [], [0x0048, 0x0054]);
        Add(0x37b0, "LAMZU Orcus V2", [0x0056], []);
        Add(0x37b0, "LAMZU LX11", [0x0058], []);
        Add(0x37b0, "LAMZU Inca V2", [0x005a], []);

        Add(0x373e, "LAMZU Maya X", [], [0x001d]); // 001C and 001E already have exact Aurora profiles
        Add(0x373e, "LAMZU Maya X V2", [], [0x0016]);
        Add(0x373e, "Vancer Akitsu 3395", [0x0009], []);
        Add(0x373e, "Vancer Akitsu 3950", [0x0038], [0x0039]);
        Add(0x373e, "Attack Shark R6", [0x0021], []);
        Add(0x373e, "Attack Shark R8", [0x003a], [0x003b]);
        Add(0x373e, "Unius Black Lotus", [0x003c], [0x003d]);
        Add(0x373e, "CRDRAKO KO-ONE 8K", [0x006a], []);

        // Gen 1 Beast X 4K (A887/A888) speaks an interrupt protocol instead.
        Add(0x36a7, "WLmouse Beast X V2", [0xa857], [0xa856]);
        Add(0x36a7, "WLmouse Beast G", [0xa861], [0xa860]);
        Add(0x36a7, "WLmouse Huan M", [0xa859], []);
        Add(0x36a7, "WLmouse Huan", [0xa864], []);
        Add(0x36a7, "WLmouse Huan / Huan M", [], [0xa863]);
        Add(0x36a7, "WLmouse Beast X Mini Pro", [0xa869], [0xa868]);
        Add(0x36a7, "WLmouse Beast X Pro", [], [0xa870]); // A871 and A882 stay on Aurora
        Add(0x36a7, "WLmouse Strider", [0xa873], [0xa872]);
        Add(0x36a7, "WLmouse Ying", [0xa875], [0xa874]);
        Add(0x36a7, "WLmouse Sword X 8K", [0xa879], [0xa878]);
        Add(0x36a7, "WLmouse Beast X Max", [0xa881], [0xa880]);
        Add(0x36a7, "WLmouse Beast X 8K", [0xa884], [0xa883]);
        Add(0x36a7, "WLmouse Beast X Mini", [0xa886], [0xa885]);

        Add(0x3770, "Hitscan Hyperlight X", [0x0136], []);
        Add(0x3770, "Hitscan Hyperlight N", [0x0194], []);
        Add(0x3770, "Hitscan 8K Dongle", [], [0x0300]); // never 1136 or 1300 (DFU)
        Add(0x2023, "MCHOSE A5 Pro", [0xf017], []);
        Add(0x2023, "MCHOSE A5 Pro Max", [0xf019], [0xf018]);
        Add(0x2023, "MCHOSE A5 Pro / Pro Max", [], [0xf013, 0xf015]);
        Add(0x2023, "MCHOSE AX5", [], [0xf024]);
        Add(0x2023, "Noir M2 Pro", [], [0xf038]);
        Add(0x2023, "Darmoshark 4K Dock", [], [0xf006]);
        Add(0x2022, "Thunderobot ML903", [0x2867], [0x2865, 0x2869]);
        // X7s Pro Max (0212/0213) uses interrupt reports, handled by NearMouse.
        Add(0x3973, "Thunderobot X7s Pro", [], [0x0210, 0x0211], receiver: LinkKind.NearLink);
        Add(0x3973, "Thunderobot X7s Ultra", [], [0x0214, 0x0215], receiver: LinkKind.NearLink);
        Add(0x3662, "Pwnage StormBreaker", [], [0x2004]);
        Add(0x3662, "Pwnage Trinity CF", [], [0x2006]);
        Add(0x3842, "EVGA X20", [], [0x2402]);
        Add(0x35ab, "Higround wireless mouse", [], [0x0004, 0x0005]);

        // Sinowealth 258A is also used by keyboards. Require the exact mouse
        // product pair, vendor-only mailbox and a single pointer as elsewhere.
        Add(0x258a, "Glorious Model O Wireless", [0x2011], [0x2022]);
        Add(0x258a, "Glorious Model D Wireless", [0x2012], [0x2023]);
        Add(0x258a, "Glorious Model O- Wireless", [0x2013], [0x2024]);
        Add(0x258a, "Glorious Model D- Wireless", [0x2014], [0x2025]);
        Add(0x258a, "Glorious Model O PRO Wireless", [0x2015], [0x2027]);
        Add(0x258a, "Glorious Model D PRO Wireless", [], [0x2029]);
        Add(0x258a, "Glorious Series One PRO", [0x2018], [0x2031]);
        Add(0x258a, "Glorious Model O 2 PRO", [0x2019], [0x2033]);
        Add(0x258a, "Glorious Model D 2 PRO", [0x201a], [0x2034]);
        Add(0x258a, "Glorious Model O 2 PRO 4K/8K", [0x201b], [0x2035]);
        Add(0x258a, "Glorious Model D 2 PRO 4K/8K", [0x201c], [0x2036]);
        Add(0x258a, "Glorious Series 2 PRO", [0x201d], [0x2039]);

        Add(0x33e4, "G-Wolves Fenrir Pro", [0x3608], [0x3617]);
        Add(0x33e4, "G-Wolves HTM Plus", [0x3808], []);
        Add(0x33e4, "G-Wolves 3817 Receiver", [], [0x3817]);
        Add(0x33e4, "G-Wolves HTXU", [0x5608], [0x5617]);
        Add(0x33e4, "G-Wolves HSK Pro 2.0", [0x6808], [0x6817]);

        // Legacy XVI. A receiver and its cable use different addresses in 8F.
        Add(0x33e4, "G-Wolves HTX Mini", [0x2708], [0x2717], legacy: true);
        Add(0x33e4, "G-Wolves Fenrir", [0x3508], [0x3517], legacy: true);
        Add(0x33e4, "G-Wolves Fenrir Max", [0x3708], [0x3717], legacy: true);
        Add(0x33e4, "G-Wolves VUK", [0x3908], [0x3917], legacy: true);
        Add(0x33e4, "G-Wolves HTS Ultra", [0x5308], [0x5317], legacy: true);
        Add(0x33e4, "G-Wolves HTS Plus ACE", [0x5404], [0x5403], legacy: true);
        Add(0x33e4, "G-Wolves HTS Plus", [0x5408], [0x5407, 0x5417], legacy: true);
        Add(0x33e4, "G-Wolves HTX ACE", [0x5704], [0x5703], legacy: true);
        Add(0x33e4, "G-Wolves HTX", [0x5708], [0x5707, 0x5717], legacy: true);
        Add(0x33e4, "G-Wolves HSK Pro ACE", [0x5804], [0x5803], legacy: true);
        Add(0x33e4, "G-Wolves HSK Pro", [0x5808], [0x5807, 0x5817], legacy: true);
        Add(0x33e4, "G-Wolves HSK Plus ACE", [0x5904], [0x5903], legacy: true);
        Add(0x33e4, "G-Wolves HSK Plus", [0x5908], [0x5907, 0x5917], legacy: true);
        Add(0x33e4, "G-Wolves HSK Lite", [0x7204], [0x7203], legacy: true);
        Add(0x33e4, "G-Wolves HTR", [0x7704], [0x7713], legacy: true);
        Add(0x33e4, "G-Wolves HTR Pro", [0x7708], [0x7717], legacy: true);
        Add(0x33e4, "G-Wolves HT-S2", [0x7904], [0x7913], legacy: true);
        Add(0x33e4, "G-Wolves HT-S2 Pro", [0x7908], [0x7917], legacy: true);

        // Only the FFFF:0000 feature-only variants. The FF02:0002 products
        // with overlapping IDs go directly to CompXPower without trying 83.
        Add(0x33e4, "G-Wolves HT-S ACE", [0x001a], [0x00aa], legacy: true, source: "halo-211");
        Add(0x33e4, "G-Wolves Fenrir Max Asym", [0x1619], [], source: "halo-211");
        Add(0x33e4, "G-Wolves VUK Mini", [0x2119], [], source: "halo-211");
        Add(0x33e4, "G-Wolves 8K", [], [0x3854], source: "halo-211");
        Add(0x33e4, "G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro",
            [0x5618, 0x5619, 0x5219, 0x5418, 0x5419], [], source: "halo-211");
        Add(0x33e4, "G-Wolves Lycan / Fenrir / HTX Mini / WARG",
            [0x4718, 0x4719, 0x3619, 0x3519, 0x2719, 0x4219, 0x2619], [], source: "halo-211");

        Profiles = [.. entries.Select(entry => entry.Profile)];
        Catalogue = entries.ToFrozenDictionary(entry => (entry.Profile.Vid, entry.Profile.Pid));
    }

    internal static bool Reviewed(HidProfile profile) =>
        Catalogue.TryGetValue((profile.Vid, profile.Pid), out var entry) && entry.Profile == profile;

    private static bool TryResolve(HidTarget target, out Mapping entry)
    {
        var port = target.Collection;
        return Catalogue.TryGetValue((port.Vid, port.Pid), out entry) &&
            target is { Protocol: HidProtocol.DriverCore, Kind: DeviceKind.Mouse } &&
            port is { Interface: >= 0 and <= 255, InputLength: 0, OutputLength: 0, FeatureLength: 65,
                DedicatedReport: null or 0, DirectionalReports: null } &&
            entry.Profile.Channel.Page == port.Page && entry.Profile.Channel.Usage == port.Usage &&
            (entry.Profile.Channel.Interface == null || entry.Profile.Channel.Interface == port.Interface) &&
            entry.Profile.Link == target.Link && entry.Profile.Vendor == target.Vendor;
    }

    internal static StatusRequest Request(HidTarget target)
    {
        var port = target.Collection;
        if (!TryResolve(target, out var entry)) throw new DeviceException(Failure.Unsupported);
        if (target.AutomaticRead && (!target.AutoReadCandidate ||
            target.Link is LinkKind.Receiver or LinkKind.NearLink && !target.RespondingToInput))
            throw new DeviceException(Failure.PreviewDisabled);

        // Select exactly one command and destination, even after a timeout.
        var format = entry.Format;
        bool legacy = format == Format.GWolves8F;
        var data = new byte[65];
        if (legacy)
        {
            data[2] = 2;
            data[3] = 0x8f;
            data[4] = target.Link == LinkKind.Receiver ? (byte)1 : (byte)0;
        }
        else
        {
            data[3] = port is { Vid: 0x373e, Pid: 0x0054 or 0x0032 or 0x006a } ? (byte)0 : (byte)2;
            data[4] = 2;
            data[6] = 0x83;
        }
        return new(HidExchange.Feature, data, 65, packet => Recognize(packet.Span, format))
        {
            FeatureLayout = new(0, 65),
            FeatureReadIntervalMs = 200,
            FinalFeatureDelayMs = target.Link == LinkKind.Cable ? null :
                port is { Vid: 0x37b0, Pid: 0x0001 } ? 1550 : 550,
            ProvisionalReply = packet => packet.Span[1] != 0xa3 &&
                (packet.Span[1] is not (0xa1 or 0xa2) || packet.Span[legacy ? 6 : 8] == 0)
        };
    }

    // The address and reserved bytes are not consistently echoed. Match the
    // report ID, response type, result length and command, never a raw offset.
    private static bool Recognize(ReadOnlySpan<byte> frame, Format format)
    {
        if (frame.Length != 65 || frame[0] != 0) return false;
        // A2 can mean refusal on other devices. Require both a documented
        // family and the complete command echo to accept this status.
        if (frame[1] == 0xa2)
            return format == Format.Page83WithA2 && frame[3..7] is [2, 2, 0, 0x83];
        bool legacy = format == Format.GWolves8F;
        if (frame[1] is not (0xa0 or 0xa1 or 0xa3 or 0xa4) && !(legacy && frame[1] == 2)) return false;
        // A malformed legacy level of 0x83 must not turn padding bytes
        // into a valid reading for a different command.
        if (frame[2..4] is [2, 0x8f]) return legacy;
        if (legacy) return false;
        // First-generation A5 firmware can leave the result length zero.
        if (format == Format.MchoseA5) return frame[4..7] is [0 or 2, 0, 0x83];
        return frame[4] == 2 && frame[6] == 0x83;
    }

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> frame, DateTimeOffset now) =>
        TryResolve(target, out var entry) ? Decode(frame, now, entry.Format) : Observation.Fault(Failure.Unsupported);

    internal static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now) => Decode(frame, now, Format.Page83);

    private static Observation Decode(ReadOnlySpan<byte> frame, DateTimeOffset now, Format format)
    {
        if (!Recognize(frame, format)) return Observation.Fault(Failure.InvalidReport);
        if (frame[1] == 0xa3) return Observation.Fault(Failure.Busy);
        if (frame[1] is not (0xa1 or 0xa2)) return Observation.Fault(Failure.Disconnected, LinkState.NoResponse);
        bool legacy = format == Format.GWolves8F;
        byte charging = frame[legacy ? 5 : 7], percent = frame[legacy ? 6 : 8];
        if (charging > 1 || percent > 100) return Observation.Fault(Failure.InvalidReport);
        if (percent == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        return Observation.Report(new Cell(Cell.Main, percent, null, Origin.VendorHid, now, now,
            charging == 1 ? ChargeState.Charging : ChargeState.NotCharging));
    }
}
