using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class TaskbarDetail : System.Windows.Controls.UserControl
{
    public TaskbarDetail() => InitializeComponent();

    internal static string Status(TaskbarDevice item)
    {
        var level = item.Critical ? "电量紧急" : item.Low ? "电量偏低" : "";
        var charge = item.Charging ? "充电中" : item.Full ? "已充满" : "";
        string part = DeviceRow.HeadsetName(item.Position);
        if (level.Length != 0) return part + (charge.Length == 0 ? level : level + " · " + charge);
        return part + (charge.Length == 0 ? "电量正常" : charge);
    }

    internal void Display(TaskbarDevice item, ThemePalette palette, bool top)
    {
        Resources = palette.CreateResources();
        SingleItem.Visibility = Visibility.Visible;
        OverflowItems.Visibility = Visibility.Collapsed;
        DeviceTitle.Text = item.Title;
        DeviceIcon.Data = Geometry.Parse(DeviceRow.GlyphFor(item.Kind));
        Connection.Text = $"{DeviceRow.LinkName(item.Link)}  ·  {Status(item)}";
        PartItems.Visibility = item.Parts == null ? Visibility.Collapsed : Visibility.Visible;
        PartItems.ItemsSource = BatteryTile.Create(item.Parts);
        Percentage.Text = $"{item.Percent}%";
        var accent = (SolidColorBrush)Resources["Accent"];
        var surface = (SolidColorBrush)Resources["Surface"];
        var device = TaskbarInk.DeviceBrush(item.TaskbarColor, accent, surface.Color, SystemParameters.HighContrast);
        DeviceIcon.Stroke = device;
        IconSurface.Background = device == accent ? (Brush)Resources["AccentSoft"] :
            new SolidColorBrush(device.Color) { Opacity = 0.10 };
        var color = LevelColor(item);
        Percentage.Foreground = (Brush)Resources[color];
        Fill.Background = item.TaskbarColor.HasValue ? device : Percentage.Foreground;
        Fill.RenderTransform = new ScaleTransform(item.Percent / 100d, 1);
        SetArrow(top);
    }

    private static string LevelColor(TaskbarDevice item) =>
        item.Critical ? "Critical" : item.Low ? "Warning" : item.Charging ? "Bolt" : item.Full ? "Charging" : "Accent";

    internal static int HeightFor(TaskbarDevice item) => TaskbarLayout.DetailHeight + (item.Parts == null ? 0 : 79);
    internal const int PageSize = 6;
    internal static int OverflowHeight(int count) => 69 + Math.Min(count, PageSize) * 29;

    internal void DisplayOverflow(IReadOnlyList<TaskbarDevice> devices, int visible, int page, ThemePalette palette, bool top)
    {
        Resources = palette.CreateResources();
        SingleItem.Visibility = Visibility.Collapsed;
        OverflowItems.Visibility = Visibility.Visible;
        OverflowItems.Children.Clear();
        int count = devices.Count - visible;
        int pages = (count + PageSize - 1) / PageSize;
        string pageLabel = pages <= 1 ? "" : $"    {page + 1} / {pages}";
        OverflowItems.Children.Add(new TextBlock
        {
            Text = $"其他设备  ·  {count} 台{pageLabel}", FontWeight = FontWeights.SemiBold, Height = 26, FontSize = 14
        });
        foreach (var item in TaskbarDevices.Overflow(devices, visible).Skip(page * PageSize).Take(PageSize))
        {
            var row = new DockPanel { Height = 29 };
            string color = LevelColor(item);
            var battery = new TextBlock
            {
                Text = $"{item.Percent}%", Foreground = (Brush)Resources[color],
                FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Right, Width = 48,
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(battery, Dock.Right);
            row.Children.Add(battery);
            var state = new TextBlock
            {
                Text = Status(item), FontSize = 11, Foreground = (Brush)Resources["Secondary"],
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0)
            };
            DockPanel.SetDock(state, Dock.Right);
            row.Children.Add(state);
            row.Children.Add(new TextBlock
            {
                Text = item.Title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            OverflowItems.Children.Add(row);
        }
        SetArrow(top);
    }

    private void SetArrow(bool top)
    {
        Arrow.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Arrow.RenderTransform = new ScaleTransform(1, top ? -1 : 1);
    }
}
