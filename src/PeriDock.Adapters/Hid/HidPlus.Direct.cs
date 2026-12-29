using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class HidPlus
{
    // Only the USB product name is matched here. A wireless marketing name
    // is common on the cable, and says nothing about the paired receiver.
    internal static readonly ImmutableArray<HidProfile> DirectMice =
    [
        Wired(0xc086, "Logitech G903 Wired/Wireless Gaming Mouse", "Logitech G903", "myfinder-2153", 1),
        Wired(0xc088, "G Pro Wireless Gaming Mouse", "Logitech G PRO Wireless", "myfinder-3447"),
        Wired(0xc08d, "G502 LIGHTSPEED Wireless Gaming Mouse", "Logitech G502 LIGHTSPEED", "myfinder-3568"),
        Wired(0xc094, "PRO X Wireless", "Logitech G PRO X SUPERLIGHT", "myfinder-2555"),
        Wired(0xc09a, "PRO 2 MOUSE", "Logitech PRO 2 LIGHTSPEED", "myfinder-3118", passThrough: true),
        Wired(0xc09f, "PRO X SUPERLIGHT 2c", "Logitech PRO X SUPERLIGHT 2c", "myfinder-1986"),
        Wired(0xc0a7, "G304 X LIGHTSPEED", "Logitech G304 X LIGHTSPEED", "myfinder-2773")
    ];

    private static HidProfile Wired(ushort pid, string name, string model, string source,
        int mi = 2, bool passThrough = false) =>
        new(0x046d, pid, null, [name], model, DeviceKind.Mouse, LinkKind.Cable, HidProtocol.HidPlus,
            passThrough ? new(0xff43, 0x302, 20, 20, 0, mi) : new(0xff00, 2, 20, 20, 0, mi),
            source, passThrough ? new(0xff43, 0x301, 7, 7, 0, mi) : new(0xff00, 1, 7, 7, 0, mi),
            Capabilities: BatteryCapabilities) { ReviewedForAutomatic = true };

    // Reserve the direct mouse range for descriptor inspection only. No
    // receiver PID, Bluetooth transport or guessed child slot participates.
    internal static bool CouldBeCable(ushort vid, ushort pid) => vid == 0x046d && pid is >= 0xc07d and <= 0xc0af;

    private const string FamilySource = "hidpp-direct-mouse";
    private const string FamilyModel = "Logitech G 系列鼠标";

    internal static bool IsFamilyCable(HidTarget target) =>
        target is { Protocol: HidProtocol.HidPlus, Link: LinkKind.Cable, Model: FamilyModel };

    private static bool ReviewedFamilyCable(HidProfile p) =>
        p is { Source: FamilySource, Model: FamilyModel, Kind: DeviceKind.Mouse, Link: LinkKind.Cable, Slots: 0,
            Products: [var name], Capabilities: BatteryCapabilities, Channel.Interface: 1 or 2 } &&
        CouldBeCable(p.Vid, p.Pid) && FamilyName(name) && ReviewedChannels(p, p.Channel.Interface.Value);

    // Accept unlisted G-series SKUs, not "Logitech", "Gaming Mouse", a
    // receiver label, or a substring of a firmware/update product name.
    private static bool FamilyName(string name)
    {
        if (name.Length is < 7 or > 64 || !name.All(char.IsAscii)) return false;
        var text = name.ToUpperInvariant().AsSpan();
        if (text.StartsWith("LOGITECH ")) text = text[9..];
        if (text.Length < 6 || text[0] != 'G' || !char.IsAsciiDigit(text[1]) || !char.IsAsciiDigit(text[2]) ||
            !char.IsAsciiDigit(text[3]) || text[4] != ' ') return false;
        var suffix = text[5..];
        if (suffix.StartsWith("X ")) suffix = suffix[2..];
        return suffix is "LIGHTSPEED" or "LIGHTSPEED GAMING MOUSE" or "LIGHTSPEED WIRELESS GAMING MOUSE"
            or "LIGHTSPEED WIRELESS GAMING MOUSE W/ HERO" or "WIRELESS GAMING MOUSE" or "WIRED/WIRELESS GAMING MOUSE";
    }

    // Called only on a miss in the static product index. Require the complete
    // observed desktop mouse shape. The MI01 macro keys, media and system
    // controls are descriptor evidence only. We never read any of them.
    internal static HidProfile? CableFallback(Endpoint device)
    {
        if (device is not { Link: LinkKind.Usb or LinkKind.Cable, Key.Child: null, Key.Slot: null,
                ReceiverSlots: 0, Kind: DeviceKind.Mouse or DeviceKind.Other, ConflictingUsbIdentity: false,
                DiscoveryError: Failure.None, Interfaces: { Count: 6 } ports } ||
            !CouldBeCable(ports[0].Vid, ports[0].Pid) || !FamilyName(device.Name)) return null;
        HidInterface? shortPort = null, longPort = null;
        bool pointer = false, keys = false, media = false, system = false;
        for (int i = 0; i < ports.Count; i++)
        {
            var port = ports[i];
            if (port.FeatureLength != 0 || string.IsNullOrEmpty(port.HandleKey) ||
                port.Vid != ports[0].Vid || port.Pid != ports[0].Pid || port.Revision != ports[0].Revision) return null;
            for (int j = 0; j < i; j++)
                if (string.Equals(ports[j].HandleKey, port.HandleKey, StringComparison.OrdinalIgnoreCase)) return null;
            switch (port)
            {
                case { Interface: 0, Page: 1, Usage: 2, InputLength: 9 or 14, OutputLength: 0 }: pointer = true; break;
                case { Interface: 1, Page: 1, Usage: 6, InputLength: 9, OutputLength: 0 or 2 }: keys = true; break;
                case { Interface: 1, Page: 12, Usage: 1, InputLength: 5, OutputLength: 0 }: media = true; break;
                case { Interface: 1, Page: 1, Usage: 0x80, InputLength: 2, OutputLength: 0 }: system = true; break;
                case { Interface: 1 or 2, Page: 0xff00, Usage: 1, InputLength: 7, OutputLength: 7,
                    DedicatedReport: 0x10, DirectionalReports: null }: shortPort = port; break;
                case { Interface: 1 or 2, Page: 0xff00, Usage: 2, InputLength: 20, OutputLength: 20,
                    DedicatedReport: 0x11, DirectionalReports: null }: longPort = port; break;
                default: return null;
            }
        }
        if (!pointer || !keys || !media || !system || longPort == null || shortPort?.Interface != longPort.Interface)
            return null;
        return Wired(longPort.Pid, device.Name, FamilyModel, FamilySource, longPort.Interface);
    }
}
