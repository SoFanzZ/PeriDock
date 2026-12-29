using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

public static partial class HidCatalog
{
    // Peripherals require both HID++ collections on this instance and MI.
    // PRO X headsets use a single long-report vendor channel.
    private static HidProfile[] LogitechProfiles() =>
    [
        Receiver(0xc548, "Logi Bolt", 6),
        Receiver(0xc52b, "罗技 Unifying", 6, preferShort: true),
        Receiver(0xc532, "罗技 Unifying", 6, preferShort: true),
        Receiver(0xc539, "罗技 LIGHTSPEED", 1),
        Receiver(0xc53a, "罗技 LIGHTSPEED", 1),
        Receiver(0xc53d, "罗技 LIGHTSPEED", 1),
        Receiver(0xc53f, "罗技 LIGHTSPEED", 1),
        Receiver(0xc541, "罗技 LIGHTSPEED", 1),
        Receiver(0xc543, "罗技 LIGHTSPEED", 1) with { Source = "myfinder-4503" },
        Receiver(0xc545, "罗技 LIGHTSPEED", 1),
        Receiver(0xc547, "罗技 LIGHTSPEED", 1),
        Receiver(0xc54d, "罗技 LIGHTSPEED", 1),
        .. HidPlus.DirectMice,
        new(0x046d, 0xc534, null, ["USB Receiver"], "罗技 Nano", DeviceKind.Receiver, LinkKind.Receiver,
            HidProtocol.HidPlus, ShortReport with { Interface = 1 }, "wdm-5246",
            LongReport with { Interface = 1 }, Capabilities: HidPlus.BatteryCapabilities, Slots: 2),
        new(0x046d, 0xc54f, null, ["USB Receiver", "Logitech Pro X3 Superstrike", "GPROX SUPERSTRIKE X3"],
            "Logitech PRO X3 SUPERSTRIKE", DeviceKind.Mouse, LinkKind.Receiver, HidProtocol.HidPlus,
            PassLong, "wdm-495", PassShort, Capabilities: HidPlus.BatteryCapabilities, Slots: 1)
            { ReviewedForAutomatic = true },
        new(0x046d, 0xc0a9, null, ["X3 SUPERSTRIKE"], "Logitech PRO X3 SUPERSTRIKE",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.HidPlus, PassLong, "wdm-873", PassShort,
            Capabilities: HidPlus.BatteryCapabilities) { ReviewedForAutomatic = true },
        new(0x046d, 0xc0a4, null, ["G305 X SUPERLIGHT"], "Logitech G305 X SUPERLIGHT",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.HidPlus, PassLong, "wdm-2633", PassShort,
            Capabilities: HidPlus.BatteryCapabilities) { ReviewedForAutomatic = true },
        new(0x046d, 0xc091, null, ["G903 LIGHTSPEED Wireless Gaming Mouse w/ HERO"], "Logitech G903 HERO",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.HidPlus, LongReport, "wdm-3647", ShortReport,
            Capabilities: HidPlus.BatteryCapabilities) { ReviewedForAutomatic = true },
        new(0x046d, 0x0aaa, null, ["PRO X"], "Logitech PRO X Wireless", DeviceKind.Headset, LinkKind.Receiver,
            HidProtocol.HidPlusAudio, AudioLong, "wdm-3197", new(0xff99, 1, 0, 18, 5, 3),
            Capabilities: HidPlus.BatteryCapabilities),
        new(0x046d, 0x0aba, null, ["PRO X Wireless Gaming Headset", "PRO X Lightspeed Wireless Gaming Headset"],
            "Logitech PRO X Wireless", DeviceKind.Headset, LinkKind.Receiver, HidProtocol.HidPlusAudio,
            AudioLong, "wdm-1103", new(0xff00, 1, 64, 64, 64, 3), Capabilities: HidPlus.BatteryCapabilities),
        new(0x046d, 0x0afe, null, ["G733 Gaming Headset"], "Logitech G733", DeviceKind.Headset,
            LinkKind.Receiver, HidProtocol.HidPlusAudio, AudioLong, "wdm-2152", new(0xff13, 1, 62, 62, 0, 3),
            Capabilities: HidPlus.BatteryCapabilities),
        new(0x046d, 0x0ad8, null, ["G735 Gaming Headset"], "Logitech G735", DeviceKind.Headset,
            LinkKind.Receiver, HidProtocol.CenturionF2, new(0xff03, 1, 271, 271, 271, 0), "wdm-806",
            new(0xff00, 1, 46, 0, 257, 0), Reports: new(0xf2, 0xf2)),
        AudioReceiver(0x0af7, "PRO X 2 LIGHTSPEED", "Logitech PRO X 2 LIGHTSPEED", 1250),
        AudioReceiver(0x0b18, "G522 LIGHTSPEED - Wireless Mode", "Logitech G522 LIGHTSPEED", 1147),
        AudioReceiver(0x0b21, "G325 LIGHTSPEED - Wireless Mode", "Logitech G325 LIGHTSPEED", 205),
        AudioReceiver(0x0b45, "PRO X3 LIGHTSPEED", "Logitech PRO X 3 LIGHTSPEED", 718),
        AudioReceiver(0x0b35, "A20 X HID", "ASTRO A20 X", 711, 5),
        new(0x046d, 0xc09b, null, ["PRO X 2", "PRO X SUPERLIGHT 2"], "Logitech PRO X SUPERLIGHT 2",
            DeviceKind.Mouse, LinkKind.Cable, HidProtocol.HidPlus, LongReport, "wdm-2880", ShortReport,
            Capabilities: HidPlus.BatteryCapabilities) { ReviewedForAutomatic = true },
        new(0x046d, 0xc343, null, ["G915 TKL LIGHTSPEED Wireless RGB Mechanical Gaming Keyboard", "G915 TKL"],
            "Logitech G915 TKL", DeviceKind.Keyboard, LinkKind.Cable, HidProtocol.HidPlus, LongReport,
            "wdm-1180", ShortReport, Capabilities: HidPlus.BatteryCapabilities) { ReviewedForAutomatic = true },
        new(0x046d, 0xc352, null, ["PRO X TKL", "PRO X TKL LIGHTSPEED"],
            "Logitech PRO X TKL", DeviceKind.Keyboard, LinkKind.Cable, HidProtocol.HidPlus, LongReport,
            "logi-tkl", ShortReport, Capabilities: HidPlus.BatteryCapabilities) { ReviewedForAutomatic = true },
    ];

    private static HidProfile AudioReceiver(ushort pid, string name, string label, int issue, int mi = 3)
    {
        byte id = pid == 0x0af7 ? (byte)0x51 : (byte)0x50;
        return new(0x046d, pid, null, [name], label, DeviceKind.Headset, LinkKind.Receiver,
            HidProtocol.Centurion, new(0xffa0, 1, 64, 64, 0, mi),
            $"wdm-{issue}", new(0xff13, 1, 62, 62, 0, mi), Reports: new(id, id));
    }

    private static HidShape ShortReport => new(0xff00, 1, 7, 7, 0, 2);
    private static HidShape LongReport => new(0xff00, 2, 20, 20, 0, 2);
    private static HidShape PassShort => new(0xff43, 0x0301, 7, 7, 0, 2);
    private static HidShape PassLong => new(0xff43, 0x0302, 20, 20, 0, 2);
    private static HidShape AudioLong => new(0xff43, 0x0202, 20, 20, 0, 3);

    private static HidProfile Receiver(ushort pid, string family, int slots, bool preferShort = false) =>
        new(0x046d, pid, null, pid == 0xc548
                ? ["USB Receiver", "Logi Bolt Receiver", "Logitech USB Receiver"]
                : ["USB Receiver", "Logitech USB Receiver"],
            family, DeviceKind.Receiver, LinkKind.Receiver, HidProtocol.HidPlus,
            preferShort ? ShortReport : LongReport, "hidpp", preferShort ? LongReport : ShortReport,
            Capabilities: HidPlus.BatteryCapabilities, Slots: slots)
            { ReviewedForAutomatic = slots == 1 && HidPlus.RequiresReceiverCheck(pid) };
}
