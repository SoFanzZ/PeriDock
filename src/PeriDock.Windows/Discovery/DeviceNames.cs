using System.Security.Cryptography;
using System.Text;
using PeriDock.Core;

namespace PeriDock.Windows.Discovery;

internal static class DeviceNames
{
    // Do not persist raw instance paths, addresses, or serials.
    public static string Key(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("PeriDock/v1/" + value.ToUpperInvariant())))[..32];

    public static string Display(string? value, string fallback)
    {
        var label = value is null ? "" : new string(value.Where(c => !char.IsControl(c)).Take(100).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(label) ? fallback : label;
    }

    public static Vendor Brand(string name, ushort vid = 0)
    {
        var n = name.ToUpperInvariant();
        if (n.Contains("HUAWEI") || n.Contains("FREEBUDS") || n.Contains("FREECLIP")) return Vendor.Huawei;
        if (n.Contains("NUPHY") || n.StartsWith("NODE 75 ") || n.StartsWith("NODE 100 ") || vid == 0x19f5) return Vendor.NuPhy;
        if (n.Contains("LAMZU") || vid == 0x373e) return Vendor.Lamzu;
        if (n.Contains("ATK")) return Vendor.Atk;
        return Vendor.Other;
    }

    public static DeviceKind Kind(string name)
    {
        var n = name.ToUpperInvariant();
        if (new[] { "FREEBUDS", "FREECLIP", "HEADSET", "BUDS", "AIRPODS", "耳机", "HEADPHONE" }.Any(n.Contains)) return DeviceKind.Headset;
        if (new[] { "KEYBOARD", "NUPHY", "NODE 75", "NODE 100", "键盘", "WH80" }.Any(n.Contains)) return DeviceKind.Keyboard;
        if (n.Contains("MOUSE") || n.Contains("鼠标")) return DeviceKind.Mouse;
        if (n.Contains("DONGLE") || n.Contains("RECEIVER") || n.Contains("接收器")) return DeviceKind.Receiver;
        return DeviceKind.Other;
    }
}
