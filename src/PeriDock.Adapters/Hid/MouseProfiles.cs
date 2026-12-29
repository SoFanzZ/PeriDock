using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static partial class HidCatalog
{
    // Anonymous receiver strings remain anonymous even where the user report names a specific mouse.
    // See docs/protocol-sources.md for the descriptor and protocol evidence behind the issue numbers.
    private static HidProfile[] MouseProfiles() =>
    [
        Radio(0x373b, 0x10c9, ["NK mouse NANO dongle"], "无线鼠标 · NK NANO", 1958, control: true, sibling: 20),
        Radio(0x373b, 0x1278, ["Wireless mouse 8k dongle-L"], "无线鼠标 · ATK 接收器 L", 1619, control: true, atk: true),
        Radio(0x373b, 0x101b, ["ATK Mouse 8K Dongle"], "无线鼠标 · ATK 8K", 2656, control: true, atk: true),
        Radio(0x373b, 0x11d9, ["Wireless mouse 8k dongle-L"], "无线鼠标 · ATK 接收器 L", 3183, atk: true),
        Radio(0x373b, 0x1040, ["MAD 8K DONGLE"], "无线鼠标 · MAD 8K", 841),
        Radio(0x3554, 0xf503, ["VGN Mouse 2.4G Receiver", "VGN Mouse"], "无线鼠标 · VGN", 1968),
        Radio(0x3554, 0xf505, ["VGN Dragonfly F1 MOBA"], "VGN Dragonfly F1 MOBA", 3076),
        Radio(0x3554, 0xfb56, ["Dragonfly F2 Master+"], "Dragonfly F2 Master+", 2311),
        Radio(0x3554, 0xf5f7, ["SCYROX 8K Dongle"], "无线鼠标 · SCYROX 8K", 1148),
        Radio(0x3554, 0xf50d, ["LAMZU Pro 1K Receiver"], "无线鼠标 · LAMZU Pro 1K", 2105),
        Radio(0x3554, 0xf508, ["X2H Mini"], "X2H Mini", 3726),
        new(0x3554, 0xf508, null, ["X2 V2"], "Pulsar X2 V2", DeviceKind.Mouse, LinkKind.Receiver,
            HidProtocol.CompX, new(0xff02, 2, 17, 17, 0, 1), "vigil-pulsar",
            new(0xff04, 2, 0, 0, 8, 1), Reports: new(8, 8)) { ReviewedForAutomatic = true },
        new(0x35bb, 0xd3fb, 0x0102, ["HECATE Wireless Receiver"], "无线鼠标 · HECATE",
            DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.CompX, new(0xff02, 2, 17, 17, 0, 1),
            "vigil-hecate", new(0xff04, 2, 0, 0, 8, 1), Capabilities: Capability.Percent, Reports: new(8, 8)),
        new(0x35bb, 0xd00b, null, ["HECATE G5M Pro"], "HECATE G5M Pro",
            DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.HecateG5M, new(0xff1c, 0x92, 64, 64, 0),
            "vigil-hecate", Reports: new(4, 4)),
        Radio(0x3710, 0x5406, ["Pulsar 8K Dongle"], "无线鼠标 · Pulsar 8K", 454),
        Radio(0x3554, 0xf510, ["LAMZU 4K Receiver"], "无线鼠标 · LAMZU 4K", 4036) with
            { Vendor = Vendor.Lamzu, Reports = new(8, 8) },
        Radio(0x3554, 0xf524, ["Zaopin Z1 Pro"], "Zaopin Z1 Pro", 1713) with { Reports = new(8, 8) },
        Radio(0x3554, 0xf5d5, ["Redragon Netherbane PRO"], "Redragon Netherbane Pro", 712) with { Reports = new(8, 8) },
        Radio(0x3554, 0xf5d5, ["Redragon Axe pro"], "Redragon Axe Pro", 2818) with { Reports = new(8, 8) },
        Wired(0x3554, 0xf511, "Nova Ergo Mouse", 2912) with { Reports = new(8, 8), ReviewedForAutomatic = true },
        Wired(0x3770, 0x0100, "Hitscan Hyperlight", 3433) with { Reports = new(8, 8), ReviewedForAutomatic = true },
        // Only 04 is documented here. The 03 link command is not transferable
        // from other dongles. Power-off was silent in the external trace.
        new(0x373b, 0x11fe, null, ["Wireless mouse 8k NANO dongle-L"], "无线鼠标 · ATK NANO L",
            DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.CompXSingle, new(0xff02, 2, 17, 17, 0, 1),
            "vigil-atk-10", new(0xff04, 2, 0, 0, 8, 1), Vendor.Atk, Reports: new(8, 8)),

        // A shared RF PID does not prove which mouse is plugged in. Never bind these by name.
        AtkCable(0x1015, "ATK F1 PRO MAX") with { ReviewedForAutomatic = true },
        AtkCable(0x12a9, "ATK F1 V3 ULTIMATE+") with { ReviewedForAutomatic = true },
        AtkCable(0x1293, "ATK A9 Air+") with { ReviewedForAutomatic = true },
        AtkCable(0x10c7, "VXE R1 Nearlink", sibling: 20) with { ReviewedForAutomatic = true },
        Wired(0x373b, 0x11e4, "ATK F1 ULTIMATE 2.0", 3481, Vendor.Atk) with
            { Reports = new(8, 8), ReviewedForAutomatic = true },

        // B3 06 is the sole KC2 request. The 008C sibling is a descriptor check only.
        Kc2(0x1a20, "Dragonfly 3 Turbo", 1264),
        Kc2(0x1a21, "Dragonfly 3 Turbo+", 2222),
        Kc2(0x1a22, "Dragonfly F1 V5 Turbo", 3735),
        Kc2(0x1a23, "Dragonfly F1 V5 Turbo+", 1082),
        new(0x391d, 0x1026, null, ["Dragonfly F1 V5 Turbo+"], "Dragonfly F1 V5 Turbo+",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.VgnKc2, new(0xffc1, 1, 64, 64, 0, 1), "vigil-vgn-1",
            Reports: new(0xb3, 0xb4)) { ReviewedForAutomatic = true },

        Wired(0x3554, 0xf5f6, "SCYROX V6", 1930) with { Reports = new(8, 8), ReviewedForAutomatic = true },
        Wired(0x3554, 0xf50f, "LAMZU THORN", 3456, Vendor.Lamzu) with { Reports = new(8, 8), ReviewedForAutomatic = true },
        PageMouse(0x37b0, 0x0015, "LAMZU MAYA 8K Receiver", "LAMZU Maya 8K", LinkKind.Receiver, 2477),
        PageMouse(0x36a7, 0xa882, "WLMOUSE 1K RECEIVER", "无线鼠标 · WLmouse 1K", LinkKind.Receiver, 406),
        PageMouse(0x36a7, 0xa871, "WLMOUSE BEAST X PRO", "WLmouse Beast X Pro", LinkKind.Cable, 469) with
            { ReviewedForAutomatic = true }
    ];

    private static HidProfile AtkCable(ushort pid, string product, int? sibling = null) =>
        new(0x373b, pid, null, [product], product, DeviceKind.Mouse, LinkKind.Cable,
            HidProtocol.CompX, new(0xff02, 2, 17, 17, 0, 1, sibling), "vigil-atk",
            new(0xff04, 2, 0, 0, 8, 1), Vendor.Atk, Reports: new(8, 8));

    private static HidProfile Kc2(ushort pid, string model, int issue) =>
        new(0x391d, pid, null, [model], model, DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.VgnKc2,
            new(0xffc1, 1, 64, 64, 0, 1), $"wdm-{issue}", new(0x008c, 1, 33, 33, 0, 2),
            Capabilities: pid == 0x1a23 ? Capability.Percent | Capability.Charging : Capability.Percent,
            Reports: new(0xb3, 0xb4));

    // The cable has no receiver companion. B3/06 only reads a snapshot.
    // No alternate output ID, radio slot command or configuration write.
    internal static bool ReviewedKc2Cable(HidProfile profile) =>
        profile is { Vid: 0x391d, Pid: 0x1026, Revision: null, Kind: DeviceKind.Mouse, Link: LinkKind.Cable,
            Products: ["Dragonfly F1 V5 Turbo+"], Model: "Dragonfly F1 V5 Turbo+", Protocol: HidProtocol.VgnKc2,
            Source: "vigil-vgn-1", Companion: null, SecondRole: null, Slots: 0, StatusProduct: null,
            Vendor: Vendor.Other, Reports: { Output: 0xb3, Input: 0xb4 } } &&
        profile.Capabilities == (Capability.Percent | Capability.Charging) &&
        profile.Channel == new HidShape(0xffc1, 1, 64, 64, 0, 1);

    internal static bool IsolatedKc2Cable(IReadOnlyList<HidInterface> all)
    {
        foreach (var port in all)
            if (port is { Page: 0x008c, Usage: 1 }) return false;
        return true;
    }

    private static HidProfile Radio(ushort vid, ushort pid, ImmutableArray<string> names, string label, int issue,
        bool control = false, bool atk = false, int? sibling = null) =>
        new(vid, pid, null, names, label, DeviceKind.Mouse, LinkKind.Receiver,
            control ? HidProtocol.CompXControl : HidProtocol.CompX,
            new(0xff02, 2, 17, 17, 0, 1, sibling), $"wdm-{issue}", new(0xff04, 2, 0, 0, 8, 1),
            atk ? Vendor.Atk : vid == 0x3554 && pid == 0xf50d ? Vendor.Lamzu : Vendor.Other);

    private static HidProfile Wired(ushort vid, ushort pid, string model, int issue, Vendor vendor = Vendor.Other) =>
        new(vid, pid, null, [model], model, DeviceKind.Mouse, LinkKind.Cable, HidProtocol.CompX,
            new(0xff02, 2, 17, 17, 0, 1), $"wdm-{issue}", new(0xff04, 2, 0, 0, 8, 1), vendor);

    private static HidProfile PageMouse(ushort vid, ushort pid, string name, string label, LinkKind link, int issue) =>
        new(vid, pid, null, [name], label, DeviceKind.Mouse, link, HidProtocol.Aurora,
            new(0xffff, 0, 0, 0, 65, 2), $"wdm-{issue}", Vendor: vid == 0x37b0 ? Vendor.Lamzu : Vendor.Other);
}
