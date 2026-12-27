using PeriDock.Windows.Shell;
using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

internal readonly record struct TaskbarElement(PixelRect Bounds, string ClassName, bool Actionable);
internal readonly record struct TaskbarPlacement(PixelRect Bounds, int VisibleCount, bool Compact,
    TaskbarStyle Style = TaskbarStyle.Bar, bool ShowPercentage = true, int CounterSize = TaskbarLayout.CounterWidth)
{
    public int ItemWidth => TaskbarLayout.ItemWidth(Style, ShowPercentage, Compact);
    internal bool InlineOverflow => CounterSize == 0;

    internal TaskbarRemainder? Remainder(IReadOnlyList<TaskbarDevice> devices) =>
        InlineOverflow && TaskbarDevices.OverflowMinimum(devices, VisibleCount) is { } lowest
            ? new(devices.Count - VisibleCount, lowest) : null;

    // Moving the overlay does not require rebuilding its tiles. The two icon-only
    // styles have the same footprint but still render different content.
    internal bool SameTileLayout(TaskbarPlacement other) => this with { Bounds = other.Bounds } == other;
}

internal sealed record TaskbarRemainder(int Count, TaskbarDevice Lowest);

internal static class TaskbarLayout
{
    internal const int TileWidth = 66, CompactWidth = 58, CounterWidth = 38;
    internal const int ValueCounter = 68, NamedCounter = 90;
    internal const int DetailWidth = 284, DetailHeight = 120;

    internal static int ItemWidth(TaskbarStyle style, bool showPercentage, bool compact) =>
        (style, showPercentage) switch
        {
            (_, false) => compact ? 40 : 46,
            (TaskbarStyle.Ring, _) => compact ? 68 : 76,
            _ => compact ? CompactWidth : TileWidth
        };

    internal static int? HitTest(TaskbarPlacement strip, uint dpi, int? offset) =>
        HoverTarget(strip, dpi, offset, strip.VisibleCount);

    // The first index after the tiles represents the counter only when it exists.
    internal static int? HoverTarget(TaskbarPlacement strip, uint dpi, int? offset, int count)
    {
        if (offset is not int x || x < 0 || x >= strip.Bounds.Width || dpi is < 48 or > 960) return null;
        // Divide only once so fractional tile boundaries do not drift at 125% DPI.
        int index = (int)((long)x * 96 / (strip.ItemWidth * dpi));
        if (strip.InlineOverflow && index >= strip.VisibleCount) return null;
        int target = Math.Min(index, strip.VisibleCount);
        return target < count ? target : null;
    }

    private static double Center(TaskbarPlacement strip, int index, double scale) =>
        strip.Bounds.X + (index * strip.ItemWidth + (index == strip.VisibleCount ? strip.CounterSize : strip.ItemWidth) / 2d) * scale;

    // Position in physical screen pixels first. Only the arrow's final translation is in WPF units.
    internal static double ArrowShift(TaskbarFrame frame, TaskbarPlacement strip, int index)
    {
        var detail = Detail(frame, strip, index);
        double scale = frame.Dpi / 96d;
        double shift = (Center(strip, index, scale) - detail.X - detail.Width / 2d) / scale;
        double limit = Math.Max(0, detail.Width / (2 * scale) - 30);
        return Math.Clamp(shift, -limit, limit);
    }

    internal static PixelRect Detail(TaskbarFrame frame, TaskbarPlacement strip, int index, int height = DetailHeight)
    {
        double scale = frame.Dpi / 96d;
        var bar = frame.Bounds;
        int w = Math.Min(bar.Width, (int)Math.Ceiling(DetailWidth * scale));
        int h = (int)Math.Ceiling(height * scale);
        double center = Center(strip, index, scale);
        int x = Math.Clamp((int)Math.Round(center - w / 2d), bar.X, bar.X + bar.Width - w);
        return new(x, frame.AtTop ? bar.Y + bar.Height : bar.Y - h, w, h);
    }

    internal static int DragPosition(PixelRect gap, PixelRect bounds, int left, int previous) =>
        gap.Width <= bounds.Width ? previous :
            (int)Math.Round(Math.Clamp(((double)left - gap.X) / (gap.Width - bounds.Width), 0d, 1d) * 1000);

    // All shell geometry is in physical pixels. Don't assume that the task list starts at the left edge.
    internal static PixelRect? FindGap(TaskbarFrame frame, IReadOnlyList<TaskbarElement> elements)
    {
        var bar = frame.Bounds;
        if (frame.Dpi is < 48 or > 960 || bar.Width <= bar.Height || bar.Height <= 0) return null;
        int end = bar.X + bar.Width;
        int tray = frame.Tray?.X ?? end;
        PixelRect? list = null;
        List<PixelRect> occupied = [];
        int? lastButtonEnd = null;
        foreach (var item in elements)
        {
            var r = item.Bounds;
            if (r.Width <= 0 || r.Height <= 0 || r.Y >= bar.Y + bar.Height || r.Y + r.Height <= bar.Y ||
                r.X >= end || r.X + r.Width <= bar.X) continue;
            if (item.ClassName is "TrayNotifyWnd" or "TrayClockWClass" or "ClockButton" ||
                item.ClassName.StartsWith("SystemTray.", StringComparison.Ordinal))
                tray = Math.Min(tray, r.X);
            if (item.ClassName == "MSTaskListWClass")
            {
                list = r;
                continue;
            }
            // Ignore structural hosts (Win10 ReBar, Win11 XAML islands) spanning the task list.
            if (!item.Actionable || r.Width >= bar.Width / 2) continue;
            occupied.Add(r);
            if (item.ClassName.StartsWith("Taskbar.TaskListButton", StringComparison.Ordinal))
                lastButtonEnd = Math.Max(lastButtonEnd ?? bar.X, r.X + r.Width);
        }
        // Secondary bars may omit the notification area. Use a real task-list
        // boundary or a known clock/tray element; never infer a gap from width alone.
        if (frame.Secondary && tray == end && list is { } known && known.X + known.Width <= end)
            tray = Math.Min(end - 1, known.X + known.Width);
        if (tray <= bar.X || tray >= end) return null;
        if (list is { } legacy)
        {
            // A third-party desk band may reserve part of the space before the notification area
            // without exposing any child buttons. Stay within the native task list.
            tray = Math.Min(tray, legacy.X + legacy.Width);
            foreach (var r in occupied)
                if (r.X >= legacy.X && r.X < tray)
                    lastButtonEnd = Math.Max(lastButtonEnd ?? bar.X, r.X + r.Width);
        }
        // Missing accessibility information is not evidence of free space.
        if (lastButtonEnd is not int cursor || cursor >= tray) return null;
        int margin = (int)Math.Ceiling(6 * frame.Dpi / 96d);
        PixelRect? best = null;
        void Consider(int right)
        {
            int width = right - cursor - 2 * margin;
            if (width > 0 && (best == null || width >= best.Value.Width))
                best = new(cursor + margin, bar.Y, width, bar.Height);
        }
        foreach (var rect in occupied.OrderBy(r => r.X))
        {
            if (rect.X >= tray) break;
            Consider(rect.X);
            cursor = Math.Max(cursor, rect.X + rect.Width);
        }
        Consider(tray);
        return best;
    }

    internal static TaskbarPlacement? FitAdaptive(PixelRect gap, uint dpi, int count, TaskbarPreferences options)
    {
        var normal = Fit(gap, dpi, count, options);
        if (!options.ShowPercentage || options.KeepNumbers || options.Density != TaskbarDensity.Auto ||
            normal?.VisibleCount == count) return normal;
        var icons = Fit(gap, dpi, count, options with { ShowPercentage = false });
        return icons?.VisibleCount > (normal?.VisibleCount ?? 0) ? icons : normal;
    }

    internal static bool HasRoomForWaiting(PixelRect gap, uint dpi, int count, int live, TaskbarPreferences options)
    {
        if (live == count || live == 0) return true;
        var all = FitAdaptive(gap, dpi, count, options);
        // Never take space or numbers away from a responding device just to
        // keep a placeholder. If both layouts have collapsed, keep positions.
        return all?.VisibleCount == count && (all.Value.ShowPercentage ||
            FitAdaptive(gap, dpi, live, options)?.ShowPercentage == false);
    }

    internal static TaskbarPlacement? Fit(PixelRect gap, uint dpi, int count, TaskbarPreferences? options = null)
    {
        if (dpi is < 48 or > 960 || count <= 0 || gap.Width <= 0 || gap.Height <= 0) return null;
        double scale = dpi / 96d;
        int available = (int)Math.Floor(gap.Width / scale);
        if (gap.Height < 26 * scale) return null;
        var style = options?.Style ?? TaskbarStyle.Bar;
        bool showPercentage = options?.ShowPercentage ?? true;
        int regular = ItemWidth(style, showPercentage, false);
        bool compact = gap.Height < 34 * scale || options?.Density == TaskbarDensity.Compact ||
            (count > available / regular && (options?.Density != TaskbarDensity.Regular ||
                available < regular + CounterWidth));
        int tile = compact ? ItemWidth(style, showPercentage, true) : regular;
        int extra = count > available / tile ? CounterWidth : 0;
        int visible = Math.Min(count, (available - extra) / tile);
        bool inline = visible <= 0;
        if (inline)
        {
            // A second device should never evict the only tile that fits.
            // Preserve the one-device size and order. The hover card will
            // show the remaining count and most urgent additional reading.
            if (available < tile) return null;
            visible = 1;
            extra = 0;
            if (regular <= available && gap.Height >= 34 * scale && options?.Density != TaskbarDensity.Compact)
            {
                compact = false;
                tile = regular;
            }
        }
        // Allocate devices first. Extend only into otherwise unused space.
        if (showPercentage && extra > 0)
            extra = (available - visible * tile) switch
            {
                >= NamedCounter => NamedCounter,
                >= ValueCounter => ValueCounter,
                _ => CounterWidth
            };
        int width = (int)Math.Ceiling((visible * tile + extra) * scale);
        int height = (int)Math.Ceiling((compact ? 24 : 32) * scale);
        int position = Math.Clamp(options?.Position ?? 1000, 0, 1000);
        int x = gap.X + (int)Math.Round((gap.Width - width) * (position / 1000d));
        return new(new(x, gap.Y + (gap.Height - height) / 2, width, height), visible, compact, style, showPercentage,
            inline ? 0 : extra == 0 ? CounterWidth : extra);
    }
}
