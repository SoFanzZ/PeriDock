using System.Collections.Frozen;
using System.Collections.Immutable;
using PeriDock.Core;

namespace PeriDock.Adapters.Hid;

// A family shares a battery command, not a model, pairing or battery history.
internal static partial class SharedBattery
{
    private static readonly ImmutableArray<string> Mouse = ["Gaming Mouse"];
    private static readonly ImmutableArray<string> Keyboard = ["Gaming Keyboard"];
    private static readonly ImmutableArray<string> Receiver = ["Wireless Mouse Receiver"];
    private static readonly ImmutableArray<string> KeyReceiver = ["Wireless Keyboard Receiver"];
    internal static readonly ImmutableArray<HidProfile> Profiles;
    internal static readonly ImmutableArray<HidProtocol> Protocols;
    private static readonly FrozenDictionary<(ushort, ushort), HidProfile> ById;
    private static readonly FrozenSet<ushort> RaigorVendors;

    static SharedBattery()
    {
        Profiles = BuildProfiles();
        ById = Profiles.ToFrozenDictionary(p => (p.Vid, p.Pid));
        RaigorVendors = Profiles.Where(p => p.Protocol == HidProtocol.Raigor).Select(p => p.Vid).ToFrozenSet();
        Protocols = [.. Profiles.Select(p => p.Protocol).Distinct()];
    }

    internal static bool IsFamily(HidProtocol protocol) => Protocols.Contains(protocol);
    internal static bool NeedsDirectional(ushort vid, ushort pid) =>
        ById.TryGetValue((vid, pid), out var p) && p.Protocol == HidProtocol.NearMouse;

    private static HidProfile Create(ushort vid, ushort pid, HidProtocol protocol, LinkKind link, string model)
    {
        (HidShape channel, StatusReportPair? reports) = Layout(protocol);
        bool keys = protocol is HidProtocol.EvisionKeys or HidProtocol.EvisionHubKeys or HidProtocol.SemicoKeys or HidProtocol.Iqunix;
        var kind = protocol == HidProtocol.HecateCable ? DeviceKind.Headset : keys ? DeviceKind.Keyboard : DeviceKind.Mouse;
        bool percentOnly = protocol is HidProtocol.SinoMouse or HidProtocol.Raigor or HidProtocol.BitMouse
            or HidProtocol.NearMouse or HidProtocol.SemicoKeys or HidProtocol.SemicoMouse or HidProtocol.Iqunix;
        var products = link == LinkKind.Cable ? keys ? Keyboard : Mouse : keys ? KeyReceiver : Receiver;
        if (vid == 0x373b && pid == 0x111a) channel = channel with { Interface = 1 };
        return new(vid, pid, null, kind == DeviceKind.Headset ? [model] : products, model, kind, link, protocol,
            channel, "taskbar-family", Capabilities: percentOnly ? Capability.Percent :
                Capability.Percent | Capability.Charging, Reports: reports)
            { FamilyMatch = true, ReviewedForAutomatic = true };
    }

    private static (HidShape, StatusReportPair?) Layout(HidProtocol protocol) => protocol switch
    {
        HidProtocol.CompXPower => (new(0xff02, 2, 17, 17, 0), new(8, 8)),
        HidProtocol.BitMouse => (new(0xff05, 1, 64, 64, 0), new(8, 8)),
        HidProtocol.Raigor => (new(0xffb5, 1, 8, 8, 0), new(0xb5, 0xb5)),
        HidProtocol.SinoMouse => (new(0xff00, 1, 0, 0, 8, 1), null),
        HidProtocol.EvisionMouse or HidProtocol.EvisionG3 or HidProtocol.EvisionKeys or HidProtocol.EvisionHubKeys or HidProtocol.Iqunix =>
            (new(0xff1c, 0x92, 64, 64, 0), new(4, 4)),
        HidProtocol.ScyroxCard => (new(0xff00, 2, 64, 64, 0), new(8, 8)),
        HidProtocol.YjxMouse => (new(0xff01, 0x10, 65, 65, 0), new(0, 0)),
        HidProtocol.Crociris or HidProtocol.LauncherMouse => (new(0xff0a, 1, 65, 65, 0), new(0, 0)),
        HidProtocol.NearMouse => (new(0xffa0, 2, 64, 64, 0), new(0xa0, 0xa1)),
        HidProtocol.Icarus => (new(0xffb2, 1, 64, 64, 0), new(6, 6)),
        HidProtocol.HecateCable => (new(0xff02, 2, 64, 64, 0), new(0xe0, 0xe0)),
        HidProtocol.SemicoKeys or HidProtocol.SemicoMouse => (new(0xff02, 2, 65, 65, 0, 0), new(0, 0)),
        _ => throw new DeviceException(Failure.Unsupported)
    };

    internal static bool Reviewed(HidProfile profile) =>
        ById.TryGetValue((profile.Vid, profile.Pid), out var known) ? profile == known :
        CouldMatch(profile.Vid, profile.Pid) && profile == ReceiverFallback(profile.Vid, profile.Pid, profile.Protocol);

    internal static bool CouldMatch(ushort vid, ushort pid) => vid switch
    {
        0x373b => pid is >= 0x1000 and <= 0x1fff,
        0x3554 => pid is >= 0xf500 and <= 0xfbff and not 0xf515,
        0x1a2c => pid is >= 0x8000 and <= 0xafff,
        _ => pid is not (0 or 0xffff) && RaigorVendors.Contains(vid)
    };

    private static HidProfile? ReceiverFallback(ushort vid, ushort pid, HidProtocol protocol) => protocol switch
    {
        HidProtocol.CompXPower when vid is 0x373b or 0x3554 =>
            Create(vid, pid, protocol, LinkKind.Receiver, "CompX 鼠标") with
        {
            Channel = new(0xff02, 2, 17, 17, 0, 1),
            Companion = vid == 0x373b && Hub.Contains(pid) ? null : new(0xff04, 2, 0, 0, 8, 1)
        },
        HidProtocol.BitMouse when vid == 0x373b => Create(vid, pid, protocol, LinkKind.Receiver, "ATK / VXE Bitmouse"),
        HidProtocol.Raigor when RaigorVendors.Contains(vid) => Create(vid, pid, protocol, LinkKind.Receiver, "Raigor 鼠标"),
        HidProtocol.SemicoKeys when vid == 0x1a2c => Create(vid, pid, protocol, LinkKind.Receiver, "Semico 键盘"),
        _ => null
    };

    // Unknown IDs never get a series of probe commands. Require affirmative radio
    // evidence. CompX outside the ATK Hub list needs an extra companion descriptor.
    internal static HidProfile? Fallback(Endpoint device)
    {
        if (device.Interfaces is not { Count: > 0 } all || !CouldMatch(all[0].Vid, all[0].Pid) ||
            !HidCatalog.NamedReceiver(device.Name)) return null;
        HidProfile? found = null;
        foreach (var port in all)
        {
            var protocol = (port.Page, port.Usage, port.InputLength) switch
            {
                (0xff02, 2, 17) => HidProtocol.CompXPower,
                (0xff05, 1, 64) => HidProtocol.BitMouse,
                (0xffb5, 1, 8) => HidProtocol.Raigor,
                (0xff02, 2, 65) => HidProtocol.SemicoKeys,
                _ => (HidProtocol?)null
            };
            if (protocol == null) continue;
            if (found != null) return null;
            found = ReceiverFallback(port.Vid, port.Pid, protocol.Value);
            if (found == null) return null;
        }
        if (found == null || !AllowsSource(found, device) || found.Channel.Select(all, out _) is not { } status ||
            !found.IsAutomaticMatch(status, all) ||
            found.Companion is { } companion && companion.Select(all, out _) == null) return null;
        return found;
    }

    private static readonly string[] DeniedNames =
        ["unknown", "firmware", "upgrade", "updater", "loader", "recovery", "dfu", "boot", "composite device",
         "keyboard + mouse", "keyboard & mouse", "keyboard/mouse", "multi-device", "other wireless receiver",
         "固件", "升级", "未知设备"];
    internal static bool AcceptName(HidProfile p, Endpoint device)
    {
        var name = device.Name.Trim();
        if (name.Length is < 2 or > 126 || name.Any(char.IsControl) ||
            name.Equals("IAP", StringComparison.OrdinalIgnoreCase) || name.Equals("ISP", StringComparison.OrdinalIgnoreCase))
            return false;
        foreach (var part in DeniedNames)
            if (name.Contains(part, StringComparison.OrdinalIgnoreCase)) return false;
        if (p.Link == LinkKind.Cable && (HidCatalog.NamedReceiver(name) ||
            name.Contains("2.4G", StringComparison.OrdinalIgnoreCase))) return false;
        if (p.Kind == DeviceKind.Headset)
            return !name.Contains("keyboard", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("mouse", StringComparison.OrdinalIgnoreCase) &&
                !name.Contains("鼠标", StringComparison.Ordinal) && !name.Contains("键盘", StringComparison.Ordinal);
        return p.Kind == DeviceKind.Mouse ? !name.Contains("keyboard", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("键盘", StringComparison.Ordinal) : !name.Contains("mouse", StringComparison.OrdinalIgnoreCase) &&
            !name.Contains("鼠标", StringComparison.Ordinal);
    }

    internal static bool AllowsSource(HidProfile p, Endpoint device)
    {
        if (device.Interfaces is not { Count: > 0 } all || !AcceptName(p, device) ||
            device.Key.Child != null || device.ReceiverSlots != 0 ||
            device.Key.Slot != null && !(device.Key.Slot == 1 && p.Link == LinkKind.Receiver) ||
            device.Link != LinkKind.Usb && device.Link != p.Link) return false;

        int inputs = 0;
        for (int i = 0; i < all.Count; i++)
        {
            var port = all[i];
            if (string.IsNullOrWhiteSpace(port.HandleKey)) return false;
            for (int j = 0; j < i; j++)
                if (port.HandleKey.Equals(all[j].HandleKey, StringComparison.OrdinalIgnoreCase)) return false;
            var kind = HidCatalog.FunctionOf(port);
            if (p.Kind == DeviceKind.Headset)
            {
                if (kind is DeviceKind.Mouse or DeviceKind.Keyboard or DeviceKind.Gamepad) return false;
                continue;
            }
            if (kind is DeviceKind.Gamepad or DeviceKind.Headset) return false;
            if (kind == p.Kind)
            {
                if (port.InputLength <= 0 || p.Kind == DeviceKind.Keyboard && port.Usage != 6) return false;
                inputs++;
            }
        }
        return p.Kind == DeviceKind.Headset || inputs == 1;
    }
}
