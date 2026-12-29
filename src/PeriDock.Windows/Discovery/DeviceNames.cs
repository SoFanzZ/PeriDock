using System.Security.Cryptography;
using System.Text;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static class DeviceNames
{
    private static readonly string[] HeadsetWords =
        ["FREEBUDS", "FREECLIP", "HEADSET", "BUDS", "AIRPODS", "AIR PODS", "POWERBEATS", "耳机", "耳塞",
            "HEADPHONE", "EARBUD", "EARPHONE", "耳麦", "TWS", "WF-1000", "WH-1000",
            "BEATSX", "BEATS FIT", "BEATS SOLO", "BEATS STUDIO", "BEATS FLEX"];
    private static readonly string[] KeyboardWords = ["KEYBOARD", "NUPHY", "NODE 75", "NODE 100", "键盘", "WH80"];

    // Do not persist raw instance paths, addresses, or serials.
    public static string Key(string value) => OpaqueKey(value.ToUpperInvariant());

    internal static string? InputSourceAlias(string path, ushort page, ushort usage)
    {
        if (page != 1 || usage is not (2 or 6)) return null;
        const string hid = "#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var suffix = usage == 6 ? @"\KBD" : @"\MOUSE";
        return path.EndsWith(hid + suffix, StringComparison.OrdinalIgnoreCase)
            ? Key(path[..^suffix.Length]) : null;
    }

    internal static string OpaqueKey(string value)
    {
        // Keep the v1 byte sequence and uppercase hex output stable across upgrades.
        // Bound the stack even for unusually long instance paths or non-ASCII names.
        ReadOnlySpan<byte> prefix = "PeriDock/v1/"u8;
        int length = checked(prefix.Length + Encoding.UTF8.GetByteCount(value));
        Span<byte> bytes = length <= 512 ? stackalloc byte[length] : new byte[length];
        prefix.CopyTo(bytes);
        Encoding.UTF8.GetBytes(value, bytes[prefix.Length..]);
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(bytes, digest);
        return Convert.ToHexString(digest[..16]);
    }

    private static readonly Guid SystemContainer = new("00000000-0000-0000-FFFF-FFFFFFFFFFFF");
    private static readonly Guid InvalidContainer = new("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF");

    public static bool ValidContainer(Guid? id) => id is { } value && value != Guid.Empty &&
        value != SystemContainer && value != InvalidContainer;

    public static string? ContainerHint(Guid? id) => ValidContainer(id) ? Key($"container:{id:D}") : null;

    public static string Display(string? value, string fallback)
    {
        var label = value is null ? "" : new string(value.Where(c => !char.IsControl(c)).Take(100).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(label) ? fallback : label;
    }

    public static Vendor Brand(string name, ushort vid = 0)
    {
        var n = name.ToUpperInvariant();
        if (n.Contains("HUAWEI") || n.Contains("FREEBUDS") || n.Contains("FREECLIP")) return Vendor.Huawei;
        if (n.Contains("NUPHY") || n.StartsWith("NODE 75 ", StringComparison.Ordinal) || n.StartsWith("NODE 100 ", StringComparison.Ordinal) || vid == 0x19f5) return Vendor.NuPhy;
        // 373E is shared by several brands and by their firmware loaders.
        if (n.Contains("LAMZU")) return Vendor.Lamzu;
        if (n.Contains("ATK")) return Vendor.Atk;
        return Vendor.Other;
    }

    // Bluetooth SIG Assigned Numbers, Appearance and Class of Device. The
    // categories never grant access to vendor protocols or prove a shared identity.
    internal static DeviceKind BluetoothKind(string name, bool lowEnergy, ushort? appearance, ushort? major, ushort? minor)
    {
        var standard = lowEnergy ? appearance switch
        {
            0x03c1 => DeviceKind.Keyboard,
            0x03c2 => DeviceKind.Mouse,
            0x03c4 => DeviceKind.Gamepad,
            >= 0x0940 and <= 0x0944 => DeviceKind.Headset,
            _ => DeviceKind.Other
        } : (major, minor) switch
        {
            (4, 1 or 2 or 6) => DeviceKind.Headset,
            (5, 2) => DeviceKind.Gamepad,
            (5, 0x10) => DeviceKind.Keyboard,
            (5, 0x20) => DeviceKind.Mouse,
            _ => DeviceKind.Other
        };
        return standard == DeviceKind.Other ? Kind(name) : standard;
    }

    public static DeviceKind Kind(string name)
    {
        var n = name.ToUpperInvariant();
        if (HeadsetWords.Any(n.Contains)) return DeviceKind.Headset;
        if (KeyboardWords.Any(n.Contains)) return DeviceKind.Keyboard;
        if (n.Contains("MOUSE") || n.Contains("鼠标")) return DeviceKind.Mouse;
        if (HidCatalog.NamedReceiver(name)) return DeviceKind.Receiver;
        if (n.Contains("GAMEPAD") || n.Contains("XBOX WIRELESS CONTROLLER") ||
            n.Contains("DUALSENSE") || n.Contains("游戏手柄")) return DeviceKind.Gamepad;
        return DeviceKind.Other;
    }
}
