using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop;

public partial class TaskbarDetail : System.Windows.Controls.UserControl
{
    // Only the fixed set of built-in paths is retained, never devices or readings.
    private readonly Dictionary<string, Geometry> glyphs = new(StringComparer.Ordinal);
    private readonly ScaleTransform level = new();
    private readonly MatrixTransform arrowTransform = new();
    private ThemePalette? appliedPalette;

    public TaskbarDetail()
    {
        InitializeComponent();
        Fill.RenderTransform = level;
        Arrow.RenderTransform = arrowTransform;
    }

    private void ApplyPalette(ThemePalette palette)
    {
        if (palette == appliedPalette) return;
        Resources = palette.CreateResources();
        appliedPalette = palette;
    }

    private Geometry Glyph(string path)
    {
        if (glyphs.TryGetValue(path, out var existing)) return existing;
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        glyphs.Add(path, geometry);
        return geometry;
    }

    internal static string Status(TaskbarDevice item)
    {
        if (item.WaitingForLink) return item.ActivityProblem switch
        {
            ActivityIssue.ListenerUnavailable => "活动监听暂不可用",
            ActivityIssue.SourceUnclear => "活动来源待确认",
            _ => "接收器仍在，等待设备回应"
        };
        var charge = item.Charging ? "充电中" : item.Full ? "已充满" : "";
        string part = DeviceRow.HeadsetName(item.Position);
        if (item.ChargeOnly) return "暂未上报电量";
        if (item.Percent == null) return charge.Length > 0 ? charge : item.CriticalWarning ? "电量耗尽" :
            item.Warning ? "低电档位" : item.Tier != null ? "档位上报" : "电压上报";
        var primary = part + (charge.Length != 0 ? charge : item.CriticalWarning ? "电量紧急" :
            item.Warning ? "电量偏低" : "电量正常");
        if (item.OtherWarning is not { } warning) return primary;
        return $"{primary} · {DeviceRow.HeadsetName(warning.Position)} {warning.Percent}% {(warning.Critical ? "紧急" : "偏低")}";
    }

    internal static string RemainderValue(TaskbarDevice item)
    {
        string part = DeviceRow.HeadsetName(item.Position);
        string severity = item.CriticalWarning ? "紧急" : item.Warning ? "低电" : "";
        string value = DeviceRow.FormatValue(item);
        if (part.Length == 0) return severity.Length > 0 ? $"{severity} {value}" : value;
        return severity.Length > 0 ? $"{part} {value} {severity}" : $"{part} {value}";
    }

    internal static string CompactStatus(TaskbarDevice item)
    {
        if (item.ChargeOnly) return "未报电量";
        if (item.Percent == null) return Status(item);
        string part = DeviceRow.HeadsetName(item.Position);
        if (part.Length == 0 && !item.Charging && !item.Full) return Status(item);
        return part + (item.Charging ? "充电中" : item.Full ? "已充满" :
            item.CriticalWarning ? "紧急" : item.Warning ? "低电" : "正常");
    }

    private void SetRemainder(TaskbarRemainder? remainder, int page = 0)
    {
        Remainder.Visibility = remainder == null ? Visibility.Collapsed : Visibility.Visible;
        OtherTitle.Text = remainder == null ? "" : remainder.Count == 1 ? $"另有 1 台  ·  {remainder.Lowest.Title}" :
            $"其他 {page + 1}/{remainder.Count}  ·  {remainder.Lowest.Title}";
        OtherValue.Text = remainder == null ? "" : RemainderValue(remainder.Lowest);
        OtherValue.SetResourceReference(ForegroundProperty, remainder?.Lowest.Warning == true ? "Critical" : "Secondary");
    }

    private void ClearInline()
    {
        InlineItems.Visibility = Visibility.Collapsed;
        if (InlineItems.Children.Count != 0) InlineItems.Children.Clear();
    }

    internal void Display(TaskbarDevice item, ThemePalette palette, bool top, Trend? trend = null,
        TaskbarRemainder? remainder = null)
    {
        ApplyPalette(palette);
        SingleItem.Visibility = Visibility.Visible;
        OverflowItems.Visibility = Visibility.Collapsed;
        if (OverflowItems.Children.Count != 0) OverflowItems.Children.Clear();
        DeviceTitle.Text = item.Title;
        ClearInline();
        SetRemainder(remainder);
        DeviceIcon.Data = Glyph(DeviceRow.GlyphFor(item.DisplayIcon));
        Connection.Text = item.OtherWarning == null ? $"{DeviceRow.LinkName(item.Link)}  ·  {Status(item)}" : Status(item);
        PartItems.Visibility = item.Parts == null ? Visibility.Collapsed : Visibility.Visible;
        PartItems.ItemsSource = BatteryTile.Create(item.Parts);
        Percentage.Text = DeviceRow.FormatValue(item);
        Percentage.Width = item.Volts.HasValue || item.ChargeOnly ? 94 : 60;
        RawLabel.Visibility = item.Percent == null ? Visibility.Visible : Visibility.Collapsed;
        RawLabel.Text = item.WaitingForLink ? item.ActivityProblem switch
        {
            ActivityIssue.ListenerUnavailable => "稍后自动重试",
            ActivityIssue.SourceUnclear => "请核对接收器",
            _ => "唤醒后自动更新"
        } :
            item.ChargeOnly ? "电源状态" : item.Tier.HasValue ? "电量档位" : "电池电压";
        PercentGauge.Visibility = item.Percent.HasValue ? Visibility.Visible : Visibility.Collapsed;
        var accent = (SolidColorBrush)Resources["Accent"];
        var surface = (SolidColorBrush)Resources["Surface"];
        var (device, tint) = TaskbarInk.Badge(item.TaskbarColor, accent, (SolidColorBrush)Resources["AccentSoft"],
            surface.Color, palette.HighContrast || SystemParameters.HighContrast);
        DeviceIcon.Stroke = device;
        IconSurface.Background = tint;
        var color = LevelColor(item);
        Percentage.Foreground = (Brush)Resources[color];
        Fill.Background = item.TaskbarColor.HasValue ? device : Percentage.Foreground;
        level.ScaleX = (item.Percent ?? 0) / 100d;
        if (trend == null || !item.Percent.HasValue) ClearTrend();
        else
        {
            var part = DeviceRow.HeadsetName(item.Position);
            TrendTitle.Text = part.Length == 0 ? "近 24 小时" : $"{part} · 近 24 小时";
            TrendRange.Text = trend.MinimumLabel == trend.MaximumLabel ? $"记录均为 {trend.MinimumLabel}" :
                $"{trend.MinimumLabel} – {trend.MaximumLabel}";
            TrendPlot.Stroke = (SolidColorBrush)Resources["Bolt"];
            TrendPlot.Data = trend;
            TrendPanel.Visibility = Visibility.Visible;
        }
        SetArrow(top);
    }

    internal void ReleaseContent()
    {
        ClearTrend();
        PartItems.ItemsSource = null;
        OverflowItems.Children.Clear();
        ClearInline();
        SetRemainder(null);
        DeviceTitle.Text = Connection.Text = Percentage.Text = RawLabel.Text = "";
    }

    internal void ClearTrend()
    {
        TrendPanel.Visibility = Visibility.Collapsed;
        TrendPlot.Data = null;
        TrendTitle.Text = TrendRange.Text = "";
    }

    internal static string LevelColor(TaskbarDevice item) =>
        item.Charging ? "Bolt" : item.Full ? "Charging" : item.CriticalWarning ? "Critical" : item.Warning ? "Warning" : "Accent";

    internal static int HeightFor(TaskbarDevice item, bool withTrend = false, bool inlineOverflow = false) =>
        TaskbarLayout.DetailHeight + (item.Parts == null ? 0 : 79) + (withTrend ? 92 : 0) + (inlineOverflow ? 26 : 0);
    internal const int PageSize = 6;
    private const int RowHeight = 29;
    internal static int OverflowHeight(int count) => 69 + Math.Min(count, PageSize) * RowHeight;
    internal static int Pages(int count, int rows) => (count + rows - 1) / rows;

    // The primary tile keeps its details and chart. Use the remaining space for
    // folded devices, falling back to one rotating line on short/high-DPI screens.
    internal static (int Rows, int Height) InlineLayout(TaskbarFrame bar, int baseHeight, int count)
    {
        int available = bar.Screen is { } screen
            ? (int)Math.Floor((screen.Height - bar.Bounds.Height) * 96d / bar.Dpi) - baseHeight
            : PageSize * RowHeight;
        int rows = Math.Clamp(Math.Min(count, available / RowHeight), 1, PageSize);
        return (rows, baseHeight + (rows == 1 ? 0 : rows * RowHeight));
    }

    internal void DisplayInlinePage(IReadOnlyList<TaskbarDevice> devices, int visible, int page, int rows,
        ThemePalette palette)
    {
        if (rows == 1)
        {
            var item = TaskbarDevices.Overflow(devices, visible).ElementAt(page);
            SetRemainder(new(devices.Count - visible, item), page);
            return;
        }
        InlineItems.Visibility = Visibility.Visible;
        InlineItems.Height = 26 + rows * RowHeight;
        PopulateRows(InlineItems, devices, visible, page, rows, palette);
    }

    internal void DisplayOverflow(IReadOnlyList<TaskbarDevice> devices, int visible, int page, ThemePalette palette, bool top)
    {
        ClearTrend();
        ClearInline();
        SetRemainder(null);
        ApplyPalette(palette);
        SingleItem.Visibility = Visibility.Collapsed;
        OverflowItems.Visibility = Visibility.Visible;
        PopulateRows(OverflowItems, devices, visible, page, PageSize, palette);
        SetArrow(top);
    }

    private void PopulateRows(StackPanel panel, IReadOnlyList<TaskbarDevice> devices, int visible, int page, int rows,
        ThemePalette palette)
    {
        panel.Children.Clear();
        int count = devices.Count - visible;
        int pages = Pages(count, rows);
        string pageLabel = pages <= 1 ? "" : $"    {page + 1} / {pages}";
        panel.Children.Add(new TextBlock
        {
            Text = $"其他设备  ·  {count} 台{pageLabel}", FontWeight = FontWeights.SemiBold, Height = 26, FontSize = 14
        });
        foreach (var item in TaskbarDevices.Overflow(devices, visible).Skip(page * rows).Take(rows))
        {
            var row = new DockPanel { Height = RowHeight };
            var icon = new System.Windows.Shapes.Path
            {
                Data = Glyph(DeviceRow.GlyphFor(item.DisplayIcon)), Width = 24, Height = 24, StrokeThickness = 1.8,
                Stroke = TaskbarInk.DeviceBrush(item.TaskbarColor, (SolidColorBrush)Resources["Secondary"],
                    ((SolidColorBrush)Resources["Surface"]).Color, palette.HighContrast || SystemParameters.HighContrast),
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            row.Children.Add(new Viewbox
            {
                Child = icon, Height = 17, Width = 17, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            });
            string color = LevelColor(item);
            var battery = new TextBlock
            {
                Text = DeviceRow.FormatValue(item), Foreground = (Brush)Resources[color],
                FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, Width = item.Volts.HasValue ? 62 : 48,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(battery, Dock.Right);
            row.Children.Add(battery);
            var state = new TextBlock
            {
                Text = CompactStatus(item), FontSize = 11, Foreground = (Brush)Resources["Secondary"],
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0)
            };
            DockPanel.SetDock(state, Dock.Right);
            row.Children.Add(state);
            row.Children.Add(new TextBlock
            {
                Text = item.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            panel.Children.Add(row);
        }
    }

    internal double ArrowShift { get; set; }

    private void SetArrow(bool top)
    {
        Arrow.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        arrowTransform.Matrix = new Matrix(1, 0, 0, top ? -1 : 1, ArrowShift, 0);
    }
}
