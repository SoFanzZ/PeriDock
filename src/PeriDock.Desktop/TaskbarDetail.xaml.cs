using System.Windows;
using System.Windows.Media;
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
        if (level.Length != 0) return charge.Length == 0 ? level : level + " · " + charge;
        return charge.Length == 0 ? "电量正常" : charge;
    }

    internal void Display(TaskbarDevice item, ThemePalette palette, bool top)
    {
        Resources = palette.CreateResources();
        DeviceTitle.Text = item.Title;
        DeviceIcon.Data = Geometry.Parse(DeviceRow.GlyphFor(item.Kind));
        Connection.Text = $"{DeviceRow.LinkName(item.Link)}  ·  {Status(item)}";
        Percentage.Text = $"{item.Percent}%";
        var accent = (SolidColorBrush)Resources["Accent"];
        var surface = (SolidColorBrush)Resources["Surface"];
        var device = TaskbarInk.DeviceBrush(item.TaskbarColor, accent, surface.Color, SystemParameters.HighContrast);
        DeviceIcon.Stroke = device;
        IconSurface.Background = device == accent ? (Brush)Resources["AccentSoft"] :
            new SolidColorBrush(device.Color) { Opacity = 0.10 };
        var color = item.Low ? "Critical" : item.Charging ? "Bolt" : item.Full ? "Charging" : "Accent";
        Percentage.Foreground = (Brush)Resources[color];
        Fill.Background = item.TaskbarColor.HasValue ? device : Percentage.Foreground;
        Fill.RenderTransform = new ScaleTransform(item.Percent / 100d, 1);
        Arrow.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Arrow.RenderTransform = new ScaleTransform(1, top ? -1 : 1);
    }
}
