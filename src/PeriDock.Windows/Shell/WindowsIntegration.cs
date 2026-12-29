using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Windows.Shell;

// A missing value is not proof that Windows will display a banner.
public enum NotificationBlock { None, User, Policy }

public static partial class WindowsIntegration
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "PeriDock";

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Tick;
    }

    [LibraryImport("user32.dll")]
    private static partial int GetLastInputInfo(ref LastInputInfo info);

    // Session-wide idle hint only. No input hooks, raw reports, positions or keys.
    // Both ticks use the same wrapping 32-bit millisecond counter.
    public static bool SessionIdle() => SessionIdle(out _);

    public static bool SessionIdle(out uint? ageMilliseconds)
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        bool available = GetLastInputInfo(ref info) != 0;
        uint now = unchecked((uint)Environment.TickCount);
        uint age = unchecked(now - info.Tick);
        ageMilliseconds = available && age <= int.MaxValue ? age : null;
        return available && IsIdle(now, info.Tick);
    }

    internal static bool IsIdle(uint now, uint last) => unchecked(now - last) is >= 60000 and <= int.MaxValue;

    [LibraryImport("advapi32.dll")]
    private static partial int GetTokenInformation(SafeAccessTokenHandle handle, int informationClass,
        out uint elevated, int length, out int returned);

    // Only used for explicit local verification. A failed query is unknown, never a pass.
    public static bool? IsElevated()
    {
        const int tokenElevation = 20;
        try
        {
            using var self = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
            return GetTokenInformation(self.AccessToken, tokenElevation, out var elevated, sizeof(uint), out var size) != 0 &&
                size == sizeof(uint) ? elevated != 0 : null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string StartupCommand(string path) => $"\"{path}\" --background";
    public static bool AutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
        return string.Equals(key?.GetValue(Entry) as string, StartupCommand(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);
    }

    public static string? OtherStartupPath()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
        return OtherStartupPath(key?.GetValue(Entry) as string, Environment.ProcessPath);
    }

    // The registry is descriptive only. Never run, open or inspect the referenced binary.
    internal static string? OtherStartupPath(string? command, string? current)
    {
        const string suffix = "\" --background";
        if (string.IsNullOrWhiteSpace(command) || command.Length > 1040 || command[0] != '"' ||
            !command.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;
        var path = command[1..^suffix.Length];
        return path.Length > 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\' &&
            !path.Any(c => c == '"' || char.IsControl(c)) &&
            Path.GetFileName(path).Equals("PeriDock.exe", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals(current, StringComparison.OrdinalIgnoreCase) ? path : null;
    }

    public static void SetAutoStart(bool enabled)
    {
        var path = Environment.ProcessPath ?? throw new InvalidOperationException();
        if (!Path.GetFileName(path).Equals("PeriDock.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException();
        using var key = Registry.CurrentUser.CreateSubKey(StartupKey);
        if (enabled) key.SetValue(Entry, StartupCommand(path), RegistryValueKind.String);
        else if (AutoStartEnabled()) key.DeleteValue(Entry, false);
    }

    public static string OfficialLabel(Vendor vendor) => vendor switch
    {
        Vendor.Atk => "打开 ATK HUB", Vendor.Lamzu => "打开 LAMZU 驱动",
        Vendor.LunaFury => "打开 LunaFury 驱动",
        Vendor.NuPhy => "打开 NuPhyIO", Vendor.Huawei => "华为官方说明", _ => "蓝牙设置"
    };

    public static string OfficialUrl(Vendor vendor) => vendor switch
    {
        Vendor.Atk => "https://hub.atk.pro/",
        Vendor.Lamzu => "https://www.lamzu.net/",
        Vendor.LunaFury => "https://mouse.lunafury.games/",
        Vendor.NuPhy => "https://drive.nuphy.io/",
        Vendor.Huawei => "https://consumer.huawei.com/cn/support/content/zh-cn00759662/",
        _ => "ms-settings:bluetooth"
    };

    public static void OpenOfficial(Vendor vendor)
    {
        using var shell = Process.Start(new ProcessStartInfo(OfficialUrl(vendor)) { UseShellExecute = true });
    }

    // A support article and the Windows Bluetooth page are not driver websites.
    public static string? DefaultDriverUrl(Vendor vendor) =>
        vendor is Vendor.Atk or Vendor.Lamzu or Vendor.NuPhy or Vendor.LunaFury ? OfficialUrl(vendor) : null;

    internal static ProcessStartInfo DriverStartInfo(string address)
    {
        if (!DriverAddress.TryParse(address, out var web))
            throw new ArgumentException("A web address is required.", nameof(address));
        return new ProcessStartInfo(web.AbsoluteUri) { UseShellExecute = true };
    }

    public static void OpenDriver(string address)
    {
        using var process = Process.Start(DriverStartInfo(address));
    }

    public static void OpenNotificationSettings()
    {
        using var process = Process.Start(new ProcessStartInfo("ms-settings:notifications") { UseShellExecute = true });
    }

    public static NotificationBlock GetNotificationBlock() => ReadNotificationBlock(static (path, name) =>
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
    });

    // SHQueryUserNotificationState can return QUNS_ACCEPTS_NOTIFICATIONS with the
    // master switch off. Respect explicit DWORDs, reading each independently.
    internal static NotificationBlock ReadNotificationBlock(Func<string, string, object?> read)
    {
        int? ReadValue(string path, string name)
        {
            try { return read(path, name) as int?; }
            catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException)
            {
                return null;
            }
        }
        if (ReadValue(@"Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications", "NoToastApplicationNotification") == 1)
            return NotificationBlock.Policy;
        return ReadValue(@"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled") == 0
            ? NotificationBlock.User : NotificationBlock.None;
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint window, char* name, int length);
    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint hwnd, out Rect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Screen, Work; public uint Flags; }

    // Respect quiet time, presentation mode, exclusive games, lock and borderless fullscreen windows.
    public static unsafe bool MayInterrupt()
    {
        if (GetNotificationBlock() != NotificationBlock.None) return false;
        if (SHQueryUserNotificationState(out int state) != 0 || state != 5) return false;
        var window = GetForegroundWindow();
        if (window == 0 || GetWindowRect(window, out var r) == 0) return false;
        // The shell desktop spans a monitor but is not a fullscreen game.
        if (window == GetShellWindow()) return true;
        char* name = stackalloc char[80];
        int count = GetClassName(window, name, 80);
        if (count > 0 && new string(name, 0, count) is "WorkerW" or "Progman") return true;
        var monitor = MonitorFromWindow(window, 2);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(monitor, ref info) == 0) return false;
        return r.Top > info.Screen.Top || r.Left > info.Screen.Left ||
               r.Bottom < info.Screen.Bottom || r.Right < info.Screen.Right;
    }
}
