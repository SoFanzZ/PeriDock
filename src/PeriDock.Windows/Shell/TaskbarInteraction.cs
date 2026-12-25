using System.Runtime.InteropServices;

namespace PeriDock.Windows.Shell;

public static partial class TaskbarNative
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out Point point);
    [LibraryImport("user32.dll")]
    private static partial nint WindowFromPoint(Point point);
    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);
    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint window, uint command);
    [LibraryImport("user32.dll")]
    private static partial nint SetWinEventHook(uint first, uint last, nint module, WinEvent callback,
        uint processId, uint threadId, uint flags);
    [LibraryImport("user32.dll")]
    private static partial int UnhookWinEvent(nint hook);

    private delegate void WinEvent(nint hook, uint eventId, nint window, int objectId, int child, uint thread, uint time);

    // Explorer promotes the taskbar above other topmost windows when its blank area is clicked.
    // Listen only on its UI thread. No code runs inside Explorer and no input is intercepted.
    public static IDisposable WatchActivation(nint bar, Action promoted) => new ActivationWatch(bar, promoted);

    private sealed class ActivationWatch : IDisposable
    {
        private readonly WinEvent callback;
        private nint hook, reorderHook;

        internal ActivationWatch(nint bar, Action promoted)
        {
            const uint foreground = 3, reorder = 0x8004, outOfContextSkipOwnProcess = 2;
            callback = (_, eventId, window, _, _, _, _) =>
            {
                if ((eventId == foreground && window == bar && hook != 0) ||
                    (eventId == reorder && reorderHook != 0 && GetForegroundWindow() == bar)) promoted();
            };
            uint thread = GetWindowThreadProcessId(bar, out uint process);
            if (thread != 0 && process != 0)
            {
                hook = SetWinEventHook(foreground, foreground, 0, callback, process, thread, outOfContextSkipOwnProcess);
                reorderHook = SetWinEventHook(reorder, reorder, 0, callback, process, thread, outOfContextSkipOwnProcess);
            }
        }

        public void Dispose()
        {
            if (hook != 0) _ = UnhookWinEvent(hook);
            if (reorderHook != 0) _ = UnhookWinEvent(reorderHook);
            hook = reorderHook = 0;
            GC.KeepAlive(callback);
        }
    }

    // Only promote our own overlay when the shell is ahead of it. Do not fight menus or steal focus.
    public static void RestoreAboveBar(nint bar, nint overlay)
    {
        if (bar == 0 || overlay == 0 || GetForegroundWindow() != bar) return;
        const uint first = 0, next = 2;
        var handle = GetWindow(bar, first);
        for (int i = 0; i < 128 && handle != 0 && handle != overlay; i++, handle = GetWindow(handle, next))
        {
            if (handle != bar) continue;
            if (GetWindowThreadProcessId(overlay, out uint owner) != 0 && owner == Environment.ProcessId)
            {
                const uint keepBoundsAndFocus = 0x0001 | 0x0002 | 0x0010 | 0x0200;
                _ = SetWindowPos(overlay, -1, 0, 0, 0, 0, keepBoundsAndFocus);
            }
            return;
        }
    }

    // The overlay stays click-through. Discard cursor coordinates outside our own rectangle.
    public static int? HoverOffset(nint bar, PixelRect bounds)
    {
        const uint root = 2;
        if (GetCursorPos(out var point) == 0 || point.X < bounds.X || point.X >= bounds.X + bounds.Width ||
            point.Y < bounds.Y || point.Y >= bounds.Y + bounds.Height ||
            GetAncestor(WindowFromPoint(point), root) != bar) return null;
        return point.X - bounds.X;
    }
}
