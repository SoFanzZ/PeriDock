using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static partial class HidCatalog
{
    private static HidProfile[] KeyboardProfiles() =>
    [
        // 05AC:024F is shared with unrelated keyboards. Require the exact name,
        // MI and both directions of the unnumbered 33-byte status report.
        Ganss("GS3104T-PRO 2.4G", "GANSS GS3104T-Pro", 5124),
        Ganss("GS3075T 2.4G", "GANSS GS3075T", 4963),
        new(0x05ac, 0x024f, null, ["F108Pro Dongle"], "AULA F108 Pro", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixLevel, new(0xff60, 0x61, 33, 33, 0, 3), "vigil-ganss",
            Capabilities: Capability.Percent, Reports: new(0, 0)),
        // 0138 on FEFE reports the internal product separately. Do not inherit the FEFC rule.
        new(0x0c45, 0xfefe, 0x0138, ["AJAZZ AK820MAX"], "AJAZZ AK820 MAX Plus", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixPage, new(0xff60, 0x61, 33, 33, 0, 3), "wdm-2854",
            new(0xff59, 0x61, 65, 65, 0, 4), Capabilities: Capability.Percent, StatusProduct: 0x8044,
            Reports: new(0, 0)),
        // Shared receiver: identify the connection, not the keyboard brand. Never open the 65-byte sibling.
        new(0x0c45, 0xfefe, null, ["2.4G Dongle"], "无线键盘 · SONiX", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixLevel, new(0xff60, 0x61, 33, 33, 0, 3, 65), "wdm-4526",
            new(0xff60, 0x61, 65, 65, 0, 4, 33), Capabilities: Capability.Percent),
        new(0x0c45, 0xfefe, null, ["EWEADN X87", "EWEADN X87 Dongle"], "EWEADN X87", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixInfo, new(0xff60, 0x61, 33, 33, 0, 3, 65), "x87"),
        new(0x0c45, 0xfefc, null, ["AULA F87ProV2C Dongle"], "AULA F87 Pro V2C", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixPage, new(0xff80, 1, 33, 33, 0, 3), "wdm-1291",
            new(0xff70, 0x71, 65, 65, 0, 4), Capabilities: Capability.Percent),
        new(0x0c45, 0xfefc, null, ["AJAZZ AK820MAX", "AJAZZ AK820MAX ULTRA", "AJAZZ AK820MAX U"],
            "AJAZZ AK820 MAX", DeviceKind.Keyboard, LinkKind.Receiver, HidProtocol.SonixPage,
            new(0xff80, 1, 33, 33, 0, 2), "wdm-3159", new(0xff70, 0x71, 65, 65, 0, 3),
            Capabilities: Capability.Percent),
        new(0x0c45, 0xfef9, null, ["NUT75 2.4G"], "Weikav NUT75", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixWide, new(0xff60, 0x61, 65, 65, 0, 3), "wdm-4878",
            new(0xff70, 0x71, 65, 65, 0, 4), Capabilities: Capability.Percent),
        new(0x1a2c, 0x8fff, null, ["X98 ATTACK SHARK", "ATTACK SHARK X98"], "Attack Shark X98",
            DeviceKind.Keyboard, LinkKind.Receiver, HidProtocol.SemicoKeyboard, new(0xff02, 2, 65, 65, 0, 0),
            "wdm-818", new(0xff01, 0xff01, 4, 0, 0, 3), Capabilities: Capability.Percent),
        Glw("MCHOSE G75 V2", 5143),
        Glw("MCHOSE G87 V2", 5237),
        Glw("MCHOSE K99 V3", 4468),
        new(0x3837, 0x2015, null, ["MCHOSE G87 V2"], "MCHOSE G87 V2", DeviceKind.Keyboard,
            LinkKind.Cable, HidProtocol.MchoseGlw, new(1, 0, 65, 65, 0, 1), "wdm-3385"),
        new(0x0c45, 0xfdfd, null, ["2.4G Dongle"], "无线键盘 · SONiX", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.SonixLevel, new(0xff60, 0x61, 33, 33, 0, 3, 65), "wdm-4946",
            new(0xff60, 0x61, 65, 65, 0, 4, 33), Capabilities: Capability.Percent),
        new(0x3554, 0xfa09, null, ["2.4G Wireless Receiver"], "无线键盘 · CompX", DeviceKind.Keyboard,
            LinkKind.Receiver, HidProtocol.ByShared, new(0xff02, 2, 20, 20, 0, 1), "wdm-5286",
            new(0xff04, 2, 0, 0, 8, 1)),
        new(0x41e4, 0x2004, null, ["MCHOSE 2.4G Wireless", "MCHOSE G98 V2"], "无线键盘 · MCHOSE",
            DeviceKind.Keyboard, LinkKind.Receiver, HidProtocol.ByControl, new(0xff02, 2, 20, 20, 0, 1),
            "wdm-4892", new(0xff01, 1, 0, 0, 8, 1)),
        Vgn(0x258a, 0x024f, "VGN V98Pro V3", 5086),
        Vgn(0x258a, 0x027b, "VGN V87 V2", 1708),
        Vgn(0x391d, 0x2a02, "VGN V108", 1294),
        Vgn(0x391d, 0x2a01, "VGN N75 V2", 2866),
    ];

    private static HidProfile Ganss(string name, string label, int source) =>
        new(0x05ac, 0x024f, null, [name], label, DeviceKind.Keyboard, LinkKind.Receiver, HidProtocol.SonixLevel,
            new(0xff60, 0x61, 33, 33, 0, 3), $"wdm-{source}", new(0xff59, 0x61, 65, 65, 0, 4),
            Capabilities: Capability.Percent, Reports: new(0, 0));

    // Only the named GLW models use this route. K87S shares this USB identifier.
    private static HidProfile Glw(string model, int issue) =>
        new(0x3837, 0x3033, null, [model + " 2.4G"], model, DeviceKind.Keyboard, LinkKind.Receiver,
            HidProtocol.MchoseGlw, new(0xff31, 0x74, 65, 65, 0, 2), $"wdm-{issue}", new(1, 0, 65, 65, 0, 1));

    private static HidProfile Vgn(ushort vid, ushort pid, string model, int issue) =>
        new(vid, pid, null, [model + " 2.4G Dongle"], model, DeviceKind.Keyboard, LinkKind.Receiver,
            HidProtocol.ByKeyboard, new(0xff02, 2, 20, 20, 0, 1), $"wdm-{issue}", new(0xff01, 1, 0, 0, 8, 1));
}
