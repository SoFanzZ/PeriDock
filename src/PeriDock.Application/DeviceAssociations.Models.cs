using System.Collections.Frozen;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Application;

public static partial class DeviceAssociations
{
    // Fixed strings only. Never return a Bluetooth friendly name, a user alias or a
    // suffix supplied by Windows. Keep variants (layout, height, generation) apart.
    // These match the keyboard labels in NuPhyReceiver.Known and NuPhyReceiver.Qmk.
    private static readonly FrozenDictionary<string, string> Keyboards = new[]
    {
        "NuPhy Node 75 LP", "NuPhy Node 75 LP ISO", "NuPhy Node 75 HP", "NuPhy Node 75 HP JIS",
        "NuPhy Node 100 LP", "NuPhy Node 100 HP", "NuPhy Air65 V3", "NuPhy Air75 V3",
        "NuPhy Air75 V3 JIS", "NuPhy Air100 V3", "NuPhy Kick75 IO", "NuPhy Halo96 V2",
        "NuPhy Halo75 V2", "NuPhy Gem80", "NuPhy Air60 V2", "NuPhy Air75 V2"
    }.ToFrozenDictionary(name => ModelKey(name, false), StringComparer.Ordinal);

    public static string? BluetoothModel(Endpoint device)
    {
        if (!device.IsBluetooth || device.Kind != DeviceKind.Keyboard ||
            device.Vendor is not (Vendor.Other or Vendor.NuPhy) || device.Name.Length is 0 or > 80) return null;
        var text = device.Name.Trim().ToUpperInvariant().AsSpan();
        if (text.Length > 2 && text[^2] == '-' && text[^1] is '1' or '2' or '3') text = text[..^2];
        var shortName = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c is ' ' or '-' or '_' or '.') continue;
            if (!char.IsAsciiLetterOrDigit(c)) return null;
            shortName.Append(c);
        }
        string key = shortName.ToString();
        if (key.StartsWith("NUPHY", StringComparison.Ordinal)) key = key[5..];
        return Keyboards.GetValueOrDefault(key);
    }

    // Match adapter-supplied labels, never bare VID/PID, path or a partial name.
    // HidProfiles, NinjaForce and NuPhyReceiver already check the product and
    // descriptor layout. A family is only a hint for the binding review.
    private static string? CatalogueKey(DeviceKind kind, LinkKind link, string? label)
    {
        if (label == null) return null;
        if (kind == DeviceKind.Keyboard && link is LinkKind.Bluetooth or LinkKind.BluetoothLE or LinkKind.Receiver or LinkKind.Cable)
        {
            string key = ModelKey(label, false);
            return Keyboards.GetValueOrDefault(key) == label ? key : null;
        }
        if (kind != DeviceKind.Mouse) return null;
        return (link, label) switch
        {
            (LinkKind.Receiver, "无线鼠标 · ATK 接收器 M") or (LinkKind.Cable, "ATK ARC 01 ULTIMATE+") => "ARC01ULTIMATE+",
            (LinkKind.NearLink or LinkKind.Cable, "ATK X1 Ultimate") => "X1ULTIMATE",
            (LinkKind.Receiver or LinkKind.Cable, "LAMZU Maya X") => "MAYAX",
            (LinkKind.Receiver or LinkKind.Cable, "LunaFury TYPE33ES" or "LunaFury TYPE33EL" or
                "LunaFury TYPE33EP" or "LunaFury TYPE33EVO" or "LunaFury TYPE33" or "LunaFury LUNA33" or
                "Vancer Akitsu Medium 3950" or "Attack Shark R5 Ultra") => ModelKey(label, false),
            (LinkKind.Receiver, "Ninjutso Sora V2 8K") or
                (LinkKind.Receiver or LinkKind.Cable, "Ninjutso Sora V2") => "NINJUTSOSORAV2",
            (LinkKind.Receiver or LinkKind.Cable, "Ninjutso Sora V3") => "NINJUTSOSORAV3",
            (LinkKind.Receiver or LinkKind.Cable, "Sprime PM1") => "SPRIMEPM1",
            _ => null
        };
    }

    // ModelKey removes these prefixes so a shortened Bluetooth name still ranks
    // with its USB counterpart. Don't let two explicitly different brands match.
    private static Vendor BrandOf(Endpoint device)
    {
        if (device.Vendor != Vendor.Other) return device.Vendor;
        var name = (device.Label ?? device.Name).AsSpan().TrimStart();
        if (name.StartsWith("NuPhy ", StringComparison.OrdinalIgnoreCase)) return Vendor.NuPhy;
        if (name.StartsWith("ATK ", StringComparison.OrdinalIgnoreCase)) return Vendor.Atk;
        if (name.StartsWith("LAMZU ", StringComparison.OrdinalIgnoreCase)) return Vendor.Lamzu;
        if (name.StartsWith("HUAWEI ", StringComparison.OrdinalIgnoreCase)) return Vendor.Huawei;
        return Vendor.Other;
    }

    private static bool Distinctive(string key)
    {
        if (key.Length < 4 || !key.Any(char.IsAsciiDigit) ||
            key is "XBOX360FORWINDOWS" or "XBOX360" ||
            key.StartsWith("BT", StringComparison.Ordinal) && !key.AsSpan(2).ContainsAnyExceptInRange('0', '9'))
            return false;
        // Short model identifiers such as K380 and G502 are common. Receiver
        // speed, firmware version and Bluetooth profile numbers are too weak.
        return key.Count(char.IsLetter) >= 2 || char.IsAsciiLetter(key[0]) && key[0] != 'V' &&
            !key.AsSpan(1).ContainsAnyExceptInRange('0', '9');
    }
}
