using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// Existing manually selectable protocols for which an identified mouse/key
// event replaces the need for a separate wireless link or wake command.
// The manual exchange is preserved. An automatic cycle sends only one getter.
internal static class InputStatus
{
    internal static IEnumerable<HidProfile> Prepare(IEnumerable<HidProfile> rows)
    {
        foreach (var p in rows)
        {
            if (p is not { Link: LinkKind.Receiver, Slots: 0, SecondRole: null, Preview: true,
                ReviewedForAutomatic: false } || !Eligible(p))
            {
                yield return p;
                continue;
            }
            var reports = p.Protocol switch
            {
                HidProtocol.CompX or HidProtocol.CompXControl or HidProtocol.CompXSingle => new StatusReportPair(8, 8),
                HidProtocol.VgnBoard or HidProtocol.CounterBoard => new StatusReportPair(4, 4),
                HidProtocol.SonixPage => new StatusReportPair(0, 0),
                _ => p.Reports
            };
            yield return p with { InputQuery = true, ReviewedForAutomatic = true, Reports = reports };
        }
    }

    private static bool Eligible(HidProfile p) => p.Protocol switch
    {
        HidProtocol.CompX or HidProtocol.CompXControl or HidProtocol.CompXSingle =>
            p.Kind == DeviceKind.Mouse && p.Revision == null &&
            p.Channel == new HidShape(0xff02, 2, 17, 17, 0, 1) &&
            p.Companion == new HidShape(0xff04, 2, 0, 0, 8, 1) &&
            (p.Vid, p.Pid) is (0x373b, 0x1278 or 0x101b or 0x11d9 or 0x1040 or 0x11fe) or
                (0x3554, 0xf503 or 0xf505 or 0xfb56 or 0xf5f7 or 0xf50d or 0xf508 or 0xf510 or 0xf524 or 0xf5d5) or
                (0x3710, 0x5406),
        HidProtocol.VgnBoard or HidProtocol.CounterBoard =>
            p is { Kind: DeviceKind.Keyboard, Companion: null } &&
            p.Channel == new HidShape(0xff1c, 0x92, 64, 64, 0, 1) &&
            (p.Vid, p.Pid) is (0x320f, 0x5088 or 0x50c3) or (0x373b, 0x1012),
        HidProtocol.SonixPage => p is { Kind: DeviceKind.Keyboard, Vid: 0x0c45, Pid: 0xfefc,
            Channel: { Page: 0xff80, Usage: 1, Input: 33, Output: 33, Feature: 0, Interface: 2 or 3 },
            Companion: { Page: 0xff70, Usage: 0x71, Input: 65, Output: 65, Interface: 3 or 4 } },
        HidProtocol.NinjaStatus => p is { Kind: DeviceKind.Mouse, Vid: 0x1915,
            Channel: { Page: 0xffa0, Usage: 1, Input: 0, Output: 0, Interface: 1 } } &&
            (p.Pid, p.Channel.Feature) is (0xae8a or 0xae8c, 74) or (0xac1c or 0xad8c, 704),
        HidProtocol.NinjaPower => p is { Kind: DeviceKind.Mouse, Vid: 0x093a, Pid: 0xeb01 or 0xeb02,
            Channel: { Page: 0xff01, Usage: 1, Input: 0, Output: 0, Feature: 16, Interface: 2, SiblingFeature: 64 } },
        _ => false
    };

    internal static bool Reviewed(HidProfile profile) => profile.InputQuery && Eligible(profile) &&
        HidCatalog.IsPublished(profile);

    // Only exact product lists may supply aliases. Family templates contain
    // generic labels such as "Gaming Mouse" and are checked separately.
    internal static bool Alias(HidProfile p, string name)
    {
        if (p.FamilyMatch || !p.InputQuery && p.Protocol is not
            (HidProtocol.DriverCore or HidProtocol.NinjaStatus or HidProtocol.NinjaPower or
                HidProtocol.RazerFeature or HidProtocol.RogDirect) ||
            name.Length is < 2 or > 126 || name.Any(char.IsControl)) return false;
        string key = Normalize(name, p.Link);
        if (key.Length < 4) return false;
        if (p is { Protocol: HidProtocol.NinjaStatus, Vid: 0x1915, Pid: 0xae11 } && key == "SORAV2")
            return p.Products.Contains("Ninjutso Sora V2");
        foreach (var original in p.Products)
        {
            string model = Normalize(original, p.Link);
            if (model == key) return true;
            if (p is { Vid: 0x0b05, Protocol: HidProtocol.RogDirect } &&
                model.StartsWith("ROG", StringComparison.Ordinal) && key == "ASUS" + model) return true;
        }
        return false;
    }

    // Strip only a terminal transport marker compatible with this USB ID.
    // Keep model, generation and link speed intact, including 1K versus 8K.
    internal static string Normalize(string value, LinkKind link)
    {
        string compact = value.Replace(" ", "").Replace("-", "").ToUpperInvariant();
        if (link == LinkKind.Receiver)
        {
            if (compact.EndsWith("DONGLE", StringComparison.Ordinal)) compact = compact[..^6];
            else if (compact.EndsWith("RECEIVER", StringComparison.Ordinal)) compact = compact[..^8];
            if (compact.EndsWith("2.4GHZ", StringComparison.Ordinal)) return compact[..^6];
            if (compact.EndsWith("2.4G", StringComparison.Ordinal)) return compact[..^4];
        }
        if (link == LinkKind.Cable)
        {
            if (compact.EndsWith("USBCABLE", StringComparison.Ordinal) ||
                compact.EndsWith("USBWIRED", StringComparison.Ordinal)) return compact[..^8];
            if (compact.EndsWith("CABLE", StringComparison.Ordinal) ||
                compact.EndsWith("WIRED", StringComparison.Ordinal)) return compact[..^5];
        }
        return compact;
    }
}
