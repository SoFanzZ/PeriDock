using System.Runtime.InteropServices;

namespace PeriDock.Windows.Shell;

public readonly record struct TaskbarFrame(nint Handle, PixelRect Bounds, PixelRect? Tray, uint Dpi, nint Foreground,
    bool AtTop = false, PixelRect? Screen = null, bool Secondary = false);

public static partial class TaskbarNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly PixelRect Pixels => new(Left, Top, Right - Left, Bottom - Top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Screen, Work; public uint Flags; }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowEx(nint parent, nint after, string className, nint title);
    [LibraryImport("user32.dll")]
    private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32.dll")]
    private static partial int GetWindowRect(nint window, out Rect rect);
    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static partial int GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();
    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(nint window, char* name, int length);
    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint processId);
    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static partial int GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(nint window, int index, int value);
    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll")]
    private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")]
    private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")]
    private static partial int GetPixel(nint dc, int x, int y);

    // Reacquire handles on every read. Explorer can restart or rebuild its notification area.
    public static TaskbarFrame? Read(PixelRect? target = null)
    {
        var primary = FindWindowEx(0, 0, "Shell_TrayWnd", 0);
        if (target == null || OnScreen(primary, target.Value)) return ReadBar(primary, false);
        nint bar = 0;
        for (int i = 0; i < 32; i++)
        {
            bar = FindWindowEx(0, bar, "Shell_SecondaryTrayWnd", 0);
            if (bar == 0) break;
            if (OnScreen(bar, target.Value)) return ReadBar(bar, true);
        }
        return null;
    }

    private static bool OnScreen(nint window, PixelRect target)
    {
        var monitor = window == 0 ? 0 : MonitorFromWindow(window, 0);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfo(monitor, ref info) != 0 && info.Screen.Pixels == target;
    }

    private static TaskbarFrame? ReadBar(nint bar, bool secondary)
    {
        if (bar == 0 || IsWindowVisible(bar) == 0 || GetWindowRect(bar, out var bounds) == 0) return null;
        var monitor = MonitorFromWindow(bar, 0);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || GetMonitorInfo(monitor, ref info) == 0) return null;

        // A visible, docked horizontal bar must fit on screen and reserve space outside
        // the work area. Skip auto-hide (even while revealed) and slide animations.
        var screen = info.Screen;
        if (bounds.Left < screen.Left || bounds.Right > screen.Right || bounds.Bottom <= bounds.Top ||
            bounds.Right - bounds.Left <= bounds.Bottom - bounds.Top) return null;
        bool top = bounds.Top == screen.Top && bounds.Bottom <= info.Work.Top;
        bool bottom = bounds.Bottom == screen.Bottom && bounds.Top >= info.Work.Bottom;
        if (!top && !bottom) return null;

        var foreground = GetForegroundWindow();
        uint dpi = GetDpiForWindow(bar);
        if (dpi == 0 || foreground == 0 || CoversScreen(foreground, screen)) return null;

        PixelRect? tray = null;
        var notify = FindWindowEx(bar, 0, "TrayNotifyWnd", 0);
        if (notify != 0 && IsWindowVisible(notify) != 0 && GetWindowRect(notify, out var area) != 0 &&
            area.Left >= bounds.Left && area.Right <= bounds.Right && area.Right > area.Left &&
            area.Top >= bounds.Top && area.Bottom <= bounds.Bottom && area.Bottom > area.Top)
            tray = area.Pixels;
        return new TaskbarFrame(bar, bounds.Pixels, tray, dpi, foreground, top, screen.Pixels, secondary);
    }

    private static unsafe bool CoversScreen(nint window, Rect screen)
    {
        if (GetWindowRect(window, out var rect) == 0) return true;
        if (rect.Left > screen.Left || rect.Right < screen.Right ||
            rect.Top > screen.Top || rect.Bottom < screen.Bottom || window == GetShellWindow()) return false;
        char* name = stackalloc char[80];
        int length = GetClassName(window, name, 80);
        var className = new ReadOnlySpan<char>(name, length);
        return !className.SequenceEqual("WorkerW") && !className.SequenceEqual("Progman");
    }

    // Sample halfway through the reserved 6 DIP margin, outside the overlay itself.
    public static int? SampleBackground(TaskbarFrame frame, PixelRect gap)
    {
        var bar = frame.Bounds;
        if (frame.Dpi is < 48 or > 960 || bar.Height < 4 || gap.Width <= 0 ||
            gap.X < bar.X || gap.Y != bar.Y || gap.Height != bar.Height) return null;
        long x = (long)gap.X + gap.Width + (int)Math.Round(3 * frame.Dpi / 96d, MidpointRounding.AwayFromZero);
        if (x > int.MaxValue || x >= (long)bar.X + bar.Width || (long)bar.Y + bar.Height > int.MaxValue ||
            (frame.Tray is { } tray && x >= tray.X) || Read(frame.Screen) != frame) return null;

        var dc = GetDC(0);
        if (dc == 0) return null;
        try
        {
            const int invalid = -1;
            int top = GetPixel(dc, (int)x, bar.Y + bar.Height / 4);
            int middle = GetPixel(dc, (int)x, bar.Y + bar.Height / 2);
            int bottom = GetPixel(dc, (int)x, bar.Y + (int)(3L * bar.Height / 4));
            if (top == invalid || middle == invalid || bottom == invalid) return null;

            // COLORREF is 0x00BBGGRR. Take the median of each channel independently.
            int Channel(int shift)
            {
                int a = (top >> shift) & 255, b = (middle >> shift) & 255, c = (bottom >> shift) & 255;
                return a + b + c - Math.Min(a, Math.Min(b, c)) - Math.Max(a, Math.Max(b, c));
            }
            return (Channel(0) << 16) | (Channel(8) << 8) | Channel(16);
        }
        finally { _ = ReleaseDC(0, dc); }
    }

    // Only change our own layered overlay. GWL_EXSTYLE is a 32-bit style mask on both architectures.
    public static bool Place(nint window, PixelRect bounds, bool adjustable = false)
    {
        if (window == 0 || bounds.Width <= 0 || bounds.Height <= 0 ||
            GetWindowThreadProcessId(window, out uint owner) == 0 || owner != Environment.ProcessId) return false;

        const int extendedStyle = -20;
        const int transparent = 0x20, toolWindow = 0x80, noActivate = 0x08000000;
        const uint keepFocusAndOwner = 0x0010 | 0x0200, frameChanged = 0x0020;
        int previous = GetWindowLong(window, extendedStyle);
        if (previous == 0 && Marshal.GetLastPInvokeError() != 0) return false;
        int style = (adjustable ? previous & ~transparent : previous | transparent) | toolWindow | noActivate;
        uint flags = keepFocusAndOwner;
        if (previous != style)
        {
            if (SetWindowLong(window, extendedStyle, style) == 0 && Marshal.GetLastPInvokeError() != 0) return false;
            flags |= frameChanged;
        }
        const int topmost = -1;
        return SetWindowPos(window, topmost, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags) != 0;
    }
}
