using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Direct cables and single-device receivers have an unnumbered status report.
// Windows includes a leading 00. Never send this request to Omni or SpeedNova.
internal static class RogDirect
{
    internal static HidProfile[] Profiles() =>
    [
        Mouse(0x1a1a, "ROG Chakram X"),
        Mouse(0x1a18, "ROG Chakram X", cable: true),
        Mouse(0x197f, "ROG Gladius III Wireless"),
        Mouse(0x197d, "ROG Gladius III Wireless", cable: true),
        Mouse(0x1a72, "ROG Gladius III Wireless AimPoint"),
        Mouse(0x1a70, "ROG Gladius III Wireless AimPoint", cable: true),
        Mouse(0x1b0c, "ROG Gladius III Wireless AimPoint EVA-02 Edition"),
        Mouse(0x1b0a, "ROG Gladius III Wireless AimPoint EVA-02 Edition", cable: true),
        Mouse(0x1a94, "ROG Harpe Ace Aim Lab Edition"),
        Mouse(0x1a92, "ROG Harpe Ace Aim Lab Edition", cable: true),
        Mouse(0x1b67, "ROG Harpe Ace Extreme", cable: true),
        Mouse(0x1b63, "ROG Harpe Ace Mini", cable: true, size: 64),
        Mouse(0x1c69, "ROG Harpe II Ace", cable: true, size: 64),
        Mouse(0x1a68, "ROG Keris Wireless AimPoint"),
        Mouse(0x1a66, "ROG Keris Wireless AimPoint", cable: true),
        Mouse(0x1b16, "ROG Keris II Ace", cable: true),
        Mouse(0x1c0c, "ROG Keris II Origin", cable: true, size: 64),
        Mouse(0x1d4c, "ROG Keris II Origin KJP", cable: true, size: 64),
        Mouse(0x1979, "ROG Spatha X"),
        Mouse(0x1977, "ROG Spatha X", cable: true),
        Mouse(0x1a8d, "ASUS TX Gaming Mouse", charge: false),
        Mouse(0x1af5, "ASUS TX Gaming Mini"),
        Mouse(0x1af3, "ASUS TX Gaming Mini", cable: true),
        Mouse(0x1c57, "TUF Gaming Mini Miku Edition", names:
            ["TUF GAMING MINI WL MOUSE MIKU", "ASUS TUF GAMING Mini Wireless Mouse Hatsune Miku Edition"],
            source: "wdm-594"),
        Mouse(0x19f4, "TUF Gaming M4 Wireless", charge: false, source: "wdm-2151"),
        Mouse(0x1a24, "ASUS MD200", port: 2, charge: false, names: ["ASUS MOUSE MD200"], source: "wdm-1223"),
        Mouse(0x1cd3, "ASUS ProArt Mouse MD301", port: 3),
        Mouse(0x1cd5, "ASUS ProArt Mouse MD301", cable: true, port: 3),

        // These models report a step, not a percentage. Do not multiply by 25.
        Mouse(0x1949, "ROG Strix Impact II Wireless", tier: true, source: "wdm-1563"),
        Mouse(0x1947, "ROG Strix Impact II Wireless", cable: true, tier: true),
        Mouse(0x18e5, "ROG Chakram", tier: true),
        Mouse(0x18e3, "ROG Chakram", cable: true, tier: true),
        Mouse(0x1960, "ROG Keris Wireless", tier: true),
        Mouse(0x195e, "ROG Keris Wireless", cable: true, tier: true),
        Mouse(0x1a59, "ROG Keris Wireless EVA Edition", tier: true),
        Mouse(0x1a57, "ROG Keris Wireless EVA Edition", cable: true, tier: true),
        Mouse(0x1908, "ROG Pugio II", tier: true),
        Mouse(0x1906, "ROG Pugio II", cable: true, tier: true),
        Mouse(0x18a0, "ROG Gladius II Wireless", port: 2, tier: true),
        Mouse(0x18b4, "ROG Strix Carry", port: 1, tier: true, charge: false),

        Board(0x1a85, "ROG Azoth"),
        Board(0x1a83, "ROG Azoth", cable: true),
        Board(0x1b3f, "ROG Azoth Extreme", cable: true),
        Board(0x1cef, "ROG Azoth Extreme SE", cable: true),
        Board(0x1c25, "ROG Azoth X"),
        Board(0x1c24, "ROG Azoth X", cable: true),
        Board(0x193e, "ROG Falchion"),
        Board(0x193c, "ROG Falchion", cable: true),
        Board(0x1b04, "ROG Falchion RX Low Profile", cable: true),
        Board(0x1aae, "ROG Strix Scope II 96 Wireless", cable: true),
        Board(0x1b78, "ROG Strix Scope II 96 RX Wireless", cable: true)
    ];

    private static HidProfile Mouse(ushort pid, string label, bool cable = false, int port = 0, int size = 65,
        bool tier = false, bool charge = true, ImmutableArray<string> names = default, string source = "rog-direct") =>
        new(0x0b05, pid, null, names.IsDefault ? [label] : names, label, DeviceKind.Mouse,
            cable ? LinkKind.Cable : LinkKind.Receiver, HidProtocol.RogDirect,
            new(0xff01, 1, size, size, 0, port, DedicatedReport: 0), source,
            Capabilities: (tier ? Capability.Tier : Capability.Percent) |
                (charge ? Capability.Charging : Capability.None))
        {
            ReviewedForAutomatic = ReviewedMouse(pid, cable) || !cable &&
                pid is 0x19f4 or 0x1a24 or 0x1c57 or 0x1949 or 0x1960 or 0x1a59 or 0x1908 or 0x18a0 or 0x18b4
        };

    // Only dedicated 12 07 receivers with a corroborated port, scale and
    // charging convention. 18E5 returns quarters, 1A8D has no charge flag.
    private static bool ReviewedMouse(ushort pid, bool cable) => cable
        ? pid is 0x1a18 or 0x197d or 0x1a70 or 0x1b0a or 0x1a92 or 0x1b67 or 0x1b63 or 0x1c69 or
            0x1a66 or 0x1b16 or 0x1c0c or 0x1d4c or 0x1977 or 0x1af3 or 0x1cd5 or
            0x1947 or 0x18e3 or 0x195e or 0x1a57 or 0x1906
        : pid is 0x1a1a or 0x197f or 0x1a72 or 0x1b0c or 0x1a94 or 0x1a68 or
            0x1979 or 0x1a8d or 0x1af5 or 0x1cd3 or 0x18e5;

    private static HidProfile Board(ushort pid, string label, bool cable = false) =>
        new(0x0b05, pid, null, [label], label, DeviceKind.Keyboard, cable ? LinkKind.Cable : LinkKind.Receiver,
            HidProtocol.RogDirect, new(0xff00, 1, 65, 65, 0, 1, DedicatedReport: 0), "rog-direct")
        {
            ReviewedForAutomatic = cable && pid is 0x1a83 or 0x1b3f or 0x1cef or 0x1c24 or
                0x193c or 0x1b04 or 0x1aae or 0x1b78
        };

    // Models with a shorter cable report and the MD301 have their own exact
    // layouts. Never fall back to another collection by length or page alone.
    internal static bool IsReviewedLayout(HidProfile profile)
    {
        if (profile is not { Vid: 0x0b05, Companion: null, Reports: null, Source: "rog-direct",
            Products.Length: 1, Link: LinkKind.Cable or LinkKind.Receiver } || profile.Products[0] != profile.Model)
            return false;
        if (profile.Kind == DeviceKind.Keyboard)
            return profile.Link == LinkKind.Cable &&
                profile.Channel == new HidShape(0xff00, 1, 65, 65, 0, 1, DedicatedReport: 0);
        if (profile.Kind != DeviceKind.Mouse || !ReviewedMouse(profile.Pid, profile.Link == LinkKind.Cable)) return false;
        if (profile.Link == LinkKind.Receiver)
        {
            var expected = profile.Pid == 0x18e5 ? Capability.Tier : Capability.Percent;
            if (profile.Pid != 0x1a8d) expected |= Capability.Charging;
            if (profile.Capabilities != expected) return false;
        }
        int size = profile.Pid is 0x1b63 or 0x1c69 or 0x1c0c or 0x1d4c ? 64 : 65;
        int port = profile.Pid is 0x1cd3 or 0x1cd5 ? 3 : 0;
        return profile.Channel == new HidShape(0xff01, 1, size, size, 0, port, DedicatedReport: 0);
    }

    // Dedicated receivers that must wait for their own mouse input. The six
    // legacy gauges expose steps only. Strix Carry has a separate cell layout.
    internal static bool ActivityLayout(HidProfile profile)
    {
        var source = profile.Pid switch
        {
            0x19f4 => "wdm-2151", 0x1a24 => "wdm-1223", 0x1c57 => "wdm-594", 0x1949 => "wdm-1563",
            _ => "rog-direct"
        };
        if (profile.Source != source) return false;
        int port = profile.Pid switch
        {
            0x1a24 or 0x18a0 => 2,
            0x18b4 => 1,
            _ => 0
        };
        if (profile.Channel != new HidShape(0xff01, 1, 65, 65, 0, port, DedicatedReport: 0)) return false;
        return profile.Pid switch
        {
            0x19f4 => profile.Products is ["TUF Gaming M4 Wireless"] && profile.Capabilities == Capability.Percent,
            0x1a24 => profile.Products is ["ASUS MOUSE MD200"] && profile.Capabilities == Capability.Percent,
            0x1c57 => profile.Products is ["TUF GAMING MINI WL MOUSE MIKU",
                "ASUS TUF GAMING Mini Wireless Mouse Hatsune Miku Edition"] &&
                profile.Capabilities == (Capability.Percent | Capability.Charging),
            0x1949 or 0x1960 or 0x1a59 or 0x1908 or 0x18a0 or 0x18b4 =>
                profile.Products.Length == 1 && profile.Products[0] == profile.Model &&
                profile.Capabilities == (profile.Pid == 0x18b4 ? Capability.Tier : Capability.Tier | Capability.Charging),
            _ => false
        };
    }

    internal static StatusRequest Request(HidTarget target)
    {
        byte[] packet = new byte[target.Collection.OutputLength];
        packet[1] = 0x12;
        packet[2] = target.Kind == DeviceKind.Keyboard ? (byte)1 : (byte)7;
        return new(HidExchange.Output, packet, packet.Length, frame => Matches(target, frame.Span))
            { ExpectedReport = 0 };
    }

    private static bool Matches(HidTarget target, ReadOnlySpan<byte> frame) =>
        frame.Length == target.Collection.InputLength && frame.Length is 64 or 65 && frame[0] == 0 &&
            (frame[1] == 0xff && frame[2] == 0xaa ||
                frame[1] == 0x12 && frame[2] == (target.Kind == DeviceKind.Keyboard ? 1 : 7));

    internal static Observation Decode(HidTarget target, ReadOnlySpan<byte> frame, DateTimeOffset now)
    {
        if (!Matches(target, frame)) return Observation.Fault(Failure.InvalidReport);
        bool keyboard = target.Kind == DeviceKind.Keyboard;
        // The dedicated receiver reports FF AA while the mouse is asleep or
        // switched off. Use the receiver back-off; do not poll every 30 seconds.
        if (frame[1] == 0xff && target is { Link: LinkKind.Receiver, Kind: DeviceKind.Mouse, AutoReadCandidate: true })
            return Observation.Fault(Failure.Disconnected, LinkState.Offline);
        if (frame[1] == 0xff || keyboard && frame[6] == 0xff && frame[7] == 0xaa)
            return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        int at = target.Collection.Pid switch
        {
            0x193c or 0x193e or 0x1b04 => 11, // Falchion: byte 6 is the coarse gauge.
            0x18b4 => 7, // replaceable AA cell
            _ => keyboard ? 6 : 5
        };
        int raw = frame[at];
        if (raw == 0) return Observation.Fault(Failure.Pending, LinkState.NoResponse);
        bool tier = (target.Capabilities & Capability.Tier) != 0;
        if (raw > (tier ? 4 : 100)) return Observation.Fault(Failure.InvalidReport);
        var charge = (target.Capabilities & Capability.Charging) == 0 ? ChargeState.Unknown :
            frame[keyboard ? 9 : 10] switch
            {
                0 => ChargeState.NotCharging, 1 => ChargeState.Charging, _ => ChargeState.Unknown
            };
        BatteryTier? band = !tier ? null : raw switch
        {
            1 => BatteryTier.Low, 2 => BatteryTier.Medium, 3 => BatteryTier.High, _ => BatteryTier.Full
        };
        return Observation.Report(new Cell(Cell.Main, tier ? null : raw, band, Origin.VendorHid, now, now, charge)
            { Steps = tier ? new(raw, 4) : null });
    }
}
