using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PeriDock.Core;

namespace PeriDock.Windows.Shell;

public static partial class WindowsIntegration
{
    private const string StartupKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Entry = "PeriDock";

    public static string StartupCommand(string path) => $"\"{path}\" --background";
    public static bool AutoStartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StartupKey);
        return string.Equals(key?.GetValue(Entry) as string, StartupCommand(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);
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

    public static string OfficialUrl(Vendor vendor) => vendor switch
    {
        Vendor.Atk => "https://hub.atk.pro/",
        Vendor.Lamzu => "https://lamzu.com/blogs/faq/what-is-aurora",
        Vendor.NuPhy => "https://drive.nuphy.io/",
        Vendor.Huawei => "https://consumer.huawei.com/cn/support/content/zh-cn00759662/",
        _ => "ms-settings:bluetooth"
    };

    public static void OpenOfficial(Vendor vendor)
    {
        using var shell = Process.Start(new ProcessStartInfo(OfficialUrl(vendor)) { UseShellExecute = true });
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int state);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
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
    public static bool MayInterrupt()
    {
        if (SHQueryUserNotificationState(out int state) != 0 || state != 5) return false;
        var window = GetForegroundWindow();
        if (window == 0 || GetWindowRect(window, out var r) == 0) return false;
        var monitor = MonitorFromWindow(window, 2);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (GetMonitorInfo(monitor, ref info) == 0) return false;
        return r.Top > info.Screen.Top || r.Left > info.Screen.Left ||
               r.Bottom < info.Screen.Bottom || r.Right < info.Screen.Right;
    }
}
