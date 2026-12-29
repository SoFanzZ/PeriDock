using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

internal static partial class HidPlus
{
    // These LIGHTSPEED IDs also appear on keyboard receivers. The profile's
    // Slots=1 is the address limit of our reader, not the hardware capacity.
    internal static bool RequiresReceiverCheck(ushort pid) =>
        pid is 0xc539 or 0xc53a or 0xc53d or 0xc53f or 0xc541 or 0xc543 or 0xc545 or 0xc547 or 0xc54d;

    private static bool ReviewedChannels(HidProfile p, int mi = 2)
    {
        if (p is not { Protocol: HidProtocol.HidPlus, Vid: 0x046d, Revision: null, Preview: true,
                ReviewedForAutomatic: true, SecondRole: null, StatusProduct: null, Reports: null }) return false;
        return p.Pid is 0xc0a4 or 0xc0a9 or 0xc54f
            ? p.Channel == new HidShape(0xff43, 0x0302, 20, 20, 0, 2) &&
              p.Companion == new HidShape(0xff43, 0x0301, 7, 7, 0, 2)
            : p.Channel == new HidShape(0xff00, 2, 20, 20, 0, mi) &&
              p.Companion == new HidShape(0xff00, 1, 7, 7, 0, mi);
    }

    internal static bool ReviewedCable(HidProfile p) =>
        DirectMice.Contains(p) || ReviewedFamilyCable(p) ||
        p is { Link: LinkKind.Cable, Slots: 0 } && ReviewedChannels(p) && p switch
        {
            { Pid: 0xc091, Kind: DeviceKind.Mouse, Products: ["G903 LIGHTSPEED Wireless Gaming Mouse w/ HERO"] } or
            { Pid: 0xc09b, Kind: DeviceKind.Mouse, Products: ["PRO X 2", "PRO X SUPERLIGHT 2"] } or
            { Pid: 0xc0a4, Kind: DeviceKind.Mouse, Products: ["G305 X SUPERLIGHT"] } or
            { Pid: 0xc0a9, Kind: DeviceKind.Mouse, Products: ["X3 SUPERSTRIKE"] } or
            { Pid: 0xc343, Kind: DeviceKind.Keyboard,
                Products: ["G915 TKL LIGHTSPEED Wireless RGB Mechanical Gaming Keyboard", "G915 TKL"] } or
            { Pid: 0xc352, Kind: DeviceKind.Keyboard, Products: ["PRO X TKL", "PRO X TKL LIGHTSPEED"] } => true,
            _ => false
        };

    internal static bool ReviewedReceiver(HidProfile p) =>
        p is { Link: LinkKind.Receiver, Slots: 1 } && ReviewedChannels(p) &&
        (p is { Pid: 0xc54f, Kind: DeviceKind.Mouse,
            Products: ["USB Receiver", "Logitech Pro X3 Superstrike", "GPROX SUPERSTRIKE X3"] } ||
         RequiresReceiverCheck(p.Pid) && p is { Kind: DeviceKind.Receiver, Products: ["USB Receiver", "Logitech USB Receiver"] });

    internal static bool AllowsAutomaticSource(HidProfile p, Endpoint device)
    {
        // MatchCore has already rejected duplicates, aliases and mismatched
        // instance IDs. Check both reports, including the short return channel.
        if (device.Interfaces is not { } ports || !(ReviewedCable(p) || ReviewedReceiver(p)) ||
            p.Channel.Select(ports, out _) is not { DedicatedReport: 0x11, DirectionalReports: null } primary ||
            p.Companion!.Value.Select(ports, out _) is not { DedicatedReport: 0x10, DirectionalReports: null } secondary ||
            string.IsNullOrEmpty(primary.HandleKey) || string.IsNullOrEmpty(secondary.HandleKey) ||
            primary.HandleKey == secondary.HandleKey) return false;
        bool keyboard = false, consumer = false, pointer = false;
        foreach (var port in ports)
        {
            if (port == primary || port == secondary) continue;
            if (port is { Page: 0xff43, Usage: 0x301 or 0x302 } or { Page: 0xff00, Usage: 1 or 2 } or
                { Page: 1, Usage: 4 or 5 }) return false;
            if (p.Link == LinkKind.Cable) continue;
            if (port is { Interface: 0 or 1, Page: 1, Usage: 2, InputLength: > 0, OutputLength: 0, FeatureLength: 0 })
            {
                if (pointer || p.Pid == 0xc54f && (port.Interface != 0 || port.InputLength != 14)) return false;
                pointer = true;
            }
            else if (p.Pid == 0xc54f)
            {
                // A genuine C54F can be named simply "USB Receiver". Require
                // its exact five collections, not just a vendor/product match.
                if (port is { Interface: 1, Page: 1, Usage: 6, InputLength: 17, OutputLength: 2, FeatureLength: 0 })
                    keyboard = true;
                else if (port is { Interface: 1, Page: 12, Usage: 1, InputLength: 5, OutputLength: 0, FeatureLength: 0 })
                    consumer = true;
                else return false;
            }
        }
        return p.Link == LinkKind.Cable || pointer && (p.Pid != 0xc54f || ports.Count == 5 && keyboard && consumer);
    }
}
