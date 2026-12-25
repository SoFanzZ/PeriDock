using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static class DeviceNames
{
    private static readonly string[] HeadsetWords =
        ["FREEBUDS", "FREECLIP", "HEADSET", "BUDS", "AIRPODS", "耳机", "HEADPHONE", "EARBUD", "EARPHONE", "耳麦", "TWS", "WF-1000", "WH-1000"];
    private static readonly string[] KeyboardWords = ["KEYBOARD", "NUPHY", "NODE 75", "NODE 100", "键盘", "WH80"];

    // Do not persist raw instance paths, addresses, or serials.
    public static string Key(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("PeriDock/v1/" + value.ToUpperInvariant())))[..32];

    public static bool ValidContainer(Guid? id) => id is { } value && value != Guid.Empty &&
        value != new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF") &&
        value != new Guid("FFFFFFFF-FFFF-FFFF-FFFF-FFFFFFFFFFFF");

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
        if (n.Contains("LAMZU") || vid == 0x373e) return Vendor.Lamzu;
        if (n.Contains("ATK")) return Vendor.Atk;
        return Vendor.Other;
    }

    public static DeviceKind Kind(string name)
    {
        var n = name.ToUpperInvariant();
        if (HeadsetWords.Any(n.Contains)) return DeviceKind.Headset;
        if (KeyboardWords.Any(n.Contains)) return DeviceKind.Keyboard;
        if (n.Contains("MOUSE") || n.Contains("鼠标")) return DeviceKind.Mouse;
        if (n.Contains("DONGLE") || n.Contains("RECEIVER") || n.Contains("接收器")) return DeviceKind.Receiver;
        return DeviceKind.Other;
    }
}
