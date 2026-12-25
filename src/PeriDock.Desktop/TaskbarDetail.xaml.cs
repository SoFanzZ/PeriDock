using System.Windows;
using System.Windows.Media;
using PeriDock.Application;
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
        var color = item.Low ? "Critical" : item.Charging ? "Bolt" : item.Full ? "Charging" : "Accent";
        Percentage.Foreground = Fill.Background = (Brush)Resources[color];
        Fill.RenderTransform = new ScaleTransform(item.Percent / 100d, 1);
        Arrow.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        Arrow.RenderTransform = new ScaleTransform(1, top ? -1 : 1);
    }
}
