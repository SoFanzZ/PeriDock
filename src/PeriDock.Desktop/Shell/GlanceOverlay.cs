using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Windows.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop.Shell;

internal sealed class GlanceOverlay : IDisposable
{
    private readonly DispatcherTimer dismiss = new();
    private Window? window;
    private PixelRect work;
    private (PixelRect Bounds, uint Dpi)? placed;
    private bool disposed;

    internal GlanceOverlay() => dismiss.Tick += OnTimeout;
    internal bool Visible => window is { IsVisible: true };

    internal static (PixelRect Bounds, int Rows)? Layout(PixelRect area, uint dpi, int count)
    {
        double scale = dpi is >= 48 and <= 960 ? dpi / 96d : 1;
        int margin = (int)Math.Ceiling(10 * scale);
        int rows = Math.Clamp((int)Math.Floor(((area.Height - 2 * margin) / scale - 72) / 58), 0, 6);
        if ((rows == 0 && count > 0) || area.Width - 2 * margin < 260 * scale || area.Height - 2 * margin < 72 * scale)
            return null;
        int width = Math.Min(area.Width - 2 * margin, (int)Math.Ceiling(336 * scale));
        int height = (int)Math.Ceiling((72 + 58 * Math.Min(count, rows)) * scale);
        return (new(area.X + area.Width - width - margin, area.Y + area.Height - height - margin, width, height), rows);
    }

    internal bool Show(IReadOnlyList<DeviceCard> cards, ThemePalette theme, int seconds)
    {
        if (disposed || !GlanceDuration.IsValid(seconds)) return false;
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        work = new(area.X, area.Y, area.Width, area.Height);
        placed = null;
        window ??= TaskbarPointer.CreateWindow("PeriDock · 电量速览", new GlanceView());
        if (!Update(cards, theme)) return false;
        dismiss.Stop();
        dismiss.Interval = TimeSpan.FromSeconds(seconds);
        dismiss.Start();
        return true;
    }

    // Never extend the timeout on ordinary monitor updates or carry stale
    // values across a disconnection while the overlay is visible.
    internal bool Update(IReadOnlyList<DeviceCard> cards, ThemePalette theme)
    {
        if (window == null) return false;
        var tiles = TaskbarDevices.ForGlance(cards, paused: false);
        var handle = new WindowInteropHelper(window).EnsureHandle();
        for (int pass = 0; pass < 2; pass++)
        {
            uint dpi = PanelPlacement.WindowDpi(handle);
            if (Layout(work, dpi, tiles.Count) is not { } box ||
                (placed != (box.Bounds, dpi) || !window.IsVisible) && !TaskbarNative.Place(handle, box.Bounds))
            {
                Dismiss();
                return false;
            }
            if (pass == 0 && PanelPlacement.WindowDpi(handle) != dpi) continue;
            placed = (box.Bounds, dpi);
            ((GlanceView)window.Content).Display(tiles, box.Rows, theme);
            if (!window.IsVisible) window.Show();
            return true;
        }
        return false;
    }

    private void OnTimeout(object? sender, EventArgs e) => Dismiss();

    internal void Dismiss()
    {
        dismiss.Stop();
        var closing = window;
        window = null;
        placed = null;
        if (closing == null) return;
        closing.DataContext = null;
        closing.Close();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        dismiss.Tick -= OnTimeout;
        Dismiss();
    }
}
