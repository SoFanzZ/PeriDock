using System.Runtime.InteropServices;

namespace PeriDock.Windows.Shell;

public readonly record struct PixelRect(int X, int Y, int Width, int Height);

public static partial class PanelPlacement
{
    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    public static uint WindowDpi(nint handle) => handle == 0 ? 0 : GetDpiForWindow(handle);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);

    public static PixelRect Fit(PixelRect work, uint dpi, int width, int height)
    {
        if (work.Width <= 0 || work.Height <= 0 || width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(work));
        double scale = dpi is >= 48 and <= 960 ? dpi / 96d : 1;
        int w = Math.Min(work.Width, (int)Math.Ceiling(width * scale));
        int h = Math.Min(work.Height, (int)Math.Ceiling(height * scale));
        int margin = (int)Math.Ceiling(2 * scale);
        return new(work.X + Math.Max(0, work.Width - w - margin),
            work.Y + Math.Max(0, work.Height - h - margin), w, h);
    }

    public static bool TryPlace(nint handle, PixelRect work, int width, int height)
    {
        if (handle == 0 || work.Width <= 0 || work.Height <= 0) return false;
        // Start in physical screen coordinates. Crossing monitors can synchronously change the HWND DPI.
        for (int pass = 0; pass < 2; pass++)
        {
            uint dpi = GetDpiForWindow(handle);
            var box = Fit(work, dpi, width, height);
            const uint keepZOrderAndFocus = 0x0004 | 0x0010 | 0x0200;
            if (SetWindowPos(handle, 0, box.X, box.Y, box.Width, box.Height, keepZOrderAndFocus) == 0) return false;
            if (GetDpiForWindow(handle) == dpi) break;
        }
        return true;
    }
}
