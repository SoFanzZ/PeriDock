using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Protocol facts extracted from the references in docs/coverage-beta10.md.
// Rows select exactly one read operation. A shared ID is never a model alias.
internal static partial class SharedBattery
{
    private static void AddCrossChecked(ImmutableArray<HidProfile>.Builder result)
    {
        const LinkKind radio = LinkKind.Receiver, usb = LinkKind.Cable, near = LinkKind.NearLink;
        string source = "batteryhub-115";
        void Group(HidProtocol protocol, LinkKind link, ushort vendor, string label, params ReadOnlySpan<ushort> products)
        {
            foreach (ushort pid in products)
                result.Add(Create(vendor, pid, protocol, link, label) with { Source = source });
        }

        foreach (var pair in QuantumStatus.Models)
            Group(HidProtocol.QuantumUsb, usb, 0x0ecb, pair.Model, pair.Cable);
        Group(HidProtocol.Telink, radio, 0x248a, "Acer OMR404", 0xff41);
        Group(HidProtocol.Telink, radio, 0x248a, "ARDOR GAMING Fury Plus", 0xff43);
        Group(HidProtocol.Telink, radio, 0x248a, "RAKK Kaptan", 0xff4b);
        Group(HidProtocol.Telink, radio, 0x248a, "MACHENIKE L7 Mix", 0xff4c);
        Group(HidProtocol.Telink, usb, 0x248a, "MACHENIKE L7 Mix", 0xff4e);
        Group(HidProtocol.MasterStatus, usb, 0x2516, "Cooler Master MM712", 0x0169);
        Group(HidProtocol.MasterStatus, usb, 0x2516, "Cooler Master MM731", 0x0167);
        Group(HidProtocol.MasterStatus, radio, 0x2516, "Cooler Master MM712 / MM731", 0x01b7);
        Group(HidProtocol.KoneAir, usb, 0x1e7d, "ROCCAT Kone Pro Air", 0x2c92);
        Group(HidProtocol.KoneAir, radio, 0x1e7d, "ROCCAT Kone Pro Air", 0x2c8e);
        Group(HidProtocol.PulseStatus, radio, 0x03f0, "HyperX Pulsefire Haste 2 Pro", 0x0cbd);
        Group(HidProtocol.BitMouse, radio, 0x373b, "ATK / VXE Bitmouse", 0x12f5, 0x12cd);
        Group(HidProtocol.LauncherMouse, radio, 0x1915, "WAIZOWL OGM", 0x0728, 0x07a0);
        Group(HidProtocol.LauncherMouse, radio, 0x1915, "Darmoshark M3 ULTRA", 0x0805);
        Group(HidProtocol.LauncherMouse, radio, 0x1915, "Darmoshark Launcher", 0x0801);
        Group(HidProtocol.LauncherMouse, radio, 0x1915, "Orbital Pathfinder", 0x0746, 0x080c);
        Group(HidProtocol.EvisionKeys, radio, 0x388d, "Lofree Hyzen 67", 0x0025);
        Group(HidProtocol.Raigor, radio, 0x2b89, "UGREEN 无线鼠标", 0x0043);
        Group(HidProtocol.Raigor, radio, 0x32c2, "Raigor 鼠标", 0x0018);
        Group(HidProtocol.Icarus, near, 0x12d1, "HUAWEI Mouse GT", 0x10dd);
        Group(HidProtocol.Icarus, near, 0x12d1, "HUAWEI Mouse CD28S", 0x10db);
        Group(HidProtocol.YjxMouse, radio, 0x25aa, "Philips Evnia 鼠标", 0x2012);
        Group(HidProtocol.YjxMouse, radio, 0xa8a4, "AJAZZ YJX 鼠标", 0x2266);
        Group(HidProtocol.YjxKeyboard, radio, 0xa8a6, "Firewing K81", 0x3353);
        Group(HidProtocol.EvisionMouse, radio, 0x3879, "WALLHACK M-001", 0x1110);
        Group(HidProtocol.EvisionMouse, radio, 0x38ee, "Akko Evision 鼠标", 0x0024, 0x0028);
        Group(HidProtocol.EvisionMouse, radio, 0x36a7, "WLmouse Evision 鼠标", 0xa887);
        Group(HidProtocol.EvisionMouse, radio, 0x3662, "Evision 鼠标", 0x0002);
        Group(HidProtocol.NearMouse, near, 0x363c, "AJAZZ G03 / G04 系列", 0xed00, 0xff93, 0xff99, 0xff9b, 0xff9d, 0xff9f);
        Group(HidProtocol.NearMouse, near, 0x046a, "CHERRY M50 Wireless", 0x01d3);
        Group(HidProtocol.SemicoMouse, radio, 0x0db0, "MSI VERSA 300 Wireless", 0xcbe2);
        Group(HidProtocol.Eweadn09, radio, 0x258a, "EWEADN A5 同协议接收器", 0x0138);
        Group(HidProtocol.AkkoDash, radio, 0x38ee, "Akko V9 Dash Pro", 0x000c);
        Group(HidProtocol.AkkoDash, radio, 0x38ee, "Akko Dash V9 Ultra", 0x000f);
        Group(HidProtocol.HoltekMouse, radio, 0x373b, "ATK 8K Nano", 0x1178);
        Group(HidProtocol.HoltekMouse, radio, 0x373b, "ATK Holtek 鼠标", 0x10f0);
        Group(HidProtocol.AjazzNl, radio, 0x363c, "AJAZZ AJ200 / AJ200P", 0xed00, 0xed05, 0xed08, 0xed0a,
            0xed0c, 0xed1c, 0xed1e, 0xed26, 0xfc08, 0xfc0a, 0xfc0c, 0xfc1c, 0xfc1e, 0xfc26);

        source = "taskbar-family";
        Group(HidProtocol.DeluxInfo, radio, 0x17ef, "Lenovo Legion M6X", 0x61af);
        Group(HidProtocol.DeluxInfo, radio, 0x17ef, "Lenovo Legion M6X Pro", 0x61b7, 0x61b8);
        Group(HidProtocol.DeluxInfo, usb, 0x248a, "Delux M800 / M800 Pro / Ninjutso Sora", 0x5b2e);
        Group(HidProtocol.DeluxInfo, radio, 0x248a, "Delux M800 / M800 Pro / Ninjutso Sora", 0x5b2f);
        Group(HidProtocol.HoltekMouse, usb, 0x373b, "ATK A9 Pro", 0x112d);
        Group(HidProtocol.HoltekMouse, usb, 0x373b, "ATK U2 Pro", 0x10ec);
        Group(HidProtocol.HoltekMouse, usb, 0x373b, "ATK X1", 0x10d8);
        Group(HidProtocol.HoltekMouse, radio, 0x046a, "CHERRY MW 5500", 0x0133);
        Group(HidProtocol.HoltekMouse, usb, 0x373b, "MADLIONS MAD G", 0x100d);
        Group(HidProtocol.HoltekMouse, radio, 0x373b, "MADLIONS MAD G", 0x100f, 0x1010);
        Group(HidProtocol.RkMouse, radio, 0x2e3c, "RK MG6 Pro", 0x00a6, 0x00e6);
        Group(HidProtocol.RkMouse, usb, 0x2e3c, "RK MG6 Pro", 0x00a5, 0x00e5);
        Group(HidProtocol.LiftElite, radio, 0x1e71, "NZXT Lift Elite", 0x2101);
        Group(HidProtocol.LiftElite, usb, 0x1e71, "NZXT Lift Elite", 0x2129);
        Group(HidProtocol.VaxeePower, radio, 0x3057, "VAXEE 1K / 4K / 8K", 0x0005, 0x1001, 0x1002, 0x2001, 0x2002);
        Group(HidProtocol.VaxeePower, usb, 0x3057, "VAXEE XE / AX / XE-S-L / XE V2", 0x1003, 0x1005, 0x1008, 0x1012);
        Group(HidProtocol.VaxeePower, usb, 0x3057, "VAXEE NP-01 / NP-01S 系列", 0x1004, 0x1006, 0x1011, 0x1013, 0x1014, 0x1015);
        Group(HidProtocol.VaxeePower, usb, 0x3057, "VAXEE x Ninjutso Sora", 0x1009);
        Group(HidProtocol.VaxeePower, usb, 0x3057, "VAXEE E1", 0x1010);

        source = "halo-211";
        Group(HidProtocol.PulseStatus, radio, 0x03f0, "HyperX Pulsefire Haste 2 S", 0x0bb8);
        Group(HidProtocol.PulseStatus, usb, 0x03f0, "HyperX Pulsefire Haste 2 S", 0x0ab8);
        Group(HidProtocol.VaxeePower, usb, 0x3710, "Pulsar eS Xlite / X2", 0x9604, 0x9605);
        Group(HidProtocol.VaxeePower, radio, 0x3710, "Pulsar eS 接收器", 0x5602);
        Group(HidProtocol.PulsarXs, usb, 0x3710, "Pulsar X2 V3 / X2A V3 / X2 V3 eS", 0x3402, 0x3404, 0x3406);
        Group(HidProtocol.PulsarXs, usb, 0x3710, "Pulsar XS-1 系列", 0x3409, 0x3410);
        Group(HidProtocol.PulsarXs, radio, 0x3710, "Pulsar X2 V3 / Xlite V4 接收器", 0x5402, 0x5403);
        Group(HidProtocol.PulsarXs, radio, 0x3710, "Pulsar Feinmann F01", 0x5404);
        Group(HidProtocol.BeiYing, radio, 0x372e, "EWEADN 无线鼠标", 0x1026, 0x1033, 0x103d, 0x1055);
        Group(HidProtocol.BeiYing, usb, 0x372e, "EWEADN S9 系列", 0x1027, 0x1029, 0x105e, 0x108d);
        Group(HidProtocol.BeiYing, radio, 0x372e, "RK M3", 0x1019);
        Group(HidProtocol.BeiYing, usb, 0x372e, "RK M3", 0x102a);
        Group(HidProtocol.BeiYing, radio, 0x372e, "MACHENIKE L9 X1", 0x101f);
        Group(HidProtocol.BeiYing, usb, 0x372e, "MACHENIKE L9 X1", 0x1020, 0x104f);
        Group(HidProtocol.CompXPower, radio, 0x3554, "Cougar Revenger Pro / Pro 4K", 0xf5dc, 0xf5df);
        Group(HidProtocol.CompXPower, usb, 0x3554, "Cougar Revenger Pro 4K", 0xf5de);
        Group(HidProtocol.CompXPower, usb, 0x3554, "CompX 8K 有线鼠标", 0xf515, 0xf59a);
        Group(HidProtocol.CompXPower, radio, 0x3554, "Redragon M916 Pro 4K", 0xf54c, 0xf55f);
        Group(HidProtocol.CompXPower, usb, 0x3554, "Redragon M916 Pro 4K", 0xf54e);
        Group(HidProtocol.CompXPower, usb, 0x3554, "Redragon M991 系列", 0xf55e);
        Group(HidProtocol.CompXPower, radio, 0x3554, "Teevolution Terra Pro", 0xf523);
        Group(HidProtocol.CompXPower, radio, 0x3554, "Chimera V2", 0xf512);
        Group(HidProtocol.CompXPower, radio, 0x3554, "GravaStar 无线鼠标", 0xf577);
        Group(HidProtocol.CompXPower, usb, 0x3554, "GravaStar Mercury X Pro 系列", 0xf549, 0xf576);
        Group(HidProtocol.CompXPower, usb, 0x1b1c, "CORSAIR SABRE v2 Pro 系列", 0x2b28, 0x2b29, 0x2b25);
        Group(HidProtocol.CompXPower, radio, 0x1b1c, "CORSAIR SABRE v2 Pro CF", 0x2b35);
        Group(HidProtocol.CompXPower, usb, 0x373b, "ATK MAD R+", 0x104b);
        Group(HidProtocol.CompXPower, usb, 0x373b, "VXE R1 Pro Max", 0x1273);
        Group(HidProtocol.CompXPower, usb, 0x373b, "ATK F1 V3 Ultimate+ / LEVIATAN+", 0x12a7, 0x129d);
        Group(HidProtocol.CompXPower, usb, 0x373b, "ATK X1 Pro Max", 0x1017);
        Group(HidProtocol.CompXPower, usb, 0x373b, "ATK A9 Plus / A9 Mini+", 0x1115, 0x128e);
        Group(HidProtocol.CompXPower, radio, 0x373b, "ATK 8K Dongle-H", 0x12cc);
        Group(HidProtocol.CompXPower, radio, 0x3710, "Pulsar LED 8K Dongle", 0x5502);
        Group(HidProtocol.CompXPower, usb, 0x3710, "Pulsar X2 / X2N CrazyLight", 0x3414, 0x3510, 0x3524);
        Group(HidProtocol.CompXPower, radio, 0x33e4, "G-Wolves 8K", 0x3854);
        Group(HidProtocol.CompXPower, usb, 0x33e4, "G-Wolves HTX Ultra / HTS Plus / HTS Plus Pro", 0x5618, 0x5619, 0x5219, 0x5418, 0x5419);
        Group(HidProtocol.CompXPower, usb, 0x33e4, "G-Wolves Lycan / Fenrir / HTX Mini / WARG", 0x4718, 0x4719, 0x3619, 0x3519, 0x2719, 0x4219, 0x2619);
        Group(HidProtocol.CompXPower, radio, 0x14a5, "iRocks M49R", 0xc018);
        Group(HidProtocol.CompXPower, radio, 0x3770, "Hitscan Hyperlight 8K", 0x0300);
        // Both IDs are shared by more than one retail model. Neither a CID
        // request nor an inferred model is needed to ask the single mouse.
        source = "batteryhub-115";
        Group(HidProtocol.CompXPower, radio, 0x260d, "DAREU CompX", 0x1175);
    }
}
