using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckPowerCards(MainWindow window, PanelViewModel vm, DeviceCard template, Action<string, double, int> layout)
    {
        DeviceCard Sample(string id, int percent, ChargeState charge)
        {
            var cell = new RecordedCell(new(Cell.Main, percent, null, Origin.Gatt, Now, Now, charge), Now);
            var view = template.Active with { Current = [cell], Last = [cell] };
            return template with { Id = id, Title = "测试键盘 · 这是一段超长的设备名称", Active = view, Channels = [view] };
        }
        var charging = Sample("power-low", 9, ChargeState.Charging);
        var complete = Sample("power-full", 100, ChargeState.Full);
        var normal = Sample("power-unknown", 100, ChargeState.Unknown);
        vm.Display([charging, complete, normal], Now.AddMinutes(12), false);
        foreach (var (scale, width) in new[] { (1d, 345), (1.25, 430), (1.5, 345), (2d, 430) })
        {
            layout($"power-cards-{(int)(scale * 100)}", scale, width);
            var list = window.DeviceList;
            var lines = Descendants<StackPanel>(list).Where(s => s.Name == "StateLine").ToArray();
            Assert.Equal(3, lines.Length);
            Assert.Equal(2, lines.Count(l => l.Visibility == Visibility.Visible));
            var labels = Descendants<TextBlock>(list).Where(t => t.Name == "StateLabel").ToArray();
            Assert.Contains(labels, label => label.Text == "充电中" && label.ActualWidth >= 32);
            Assert.Contains(labels, label => label.Text == "已充满" && label.ActualWidth >= 32);
            var times = Descendants<TextBlock>(list).Where(t => t.Name == "ReadingTime").ToArray();
            Assert.Equal(3, times.Length);
            Assert.All(times, time =>
            {
                Assert.EndsWith("12 分钟前", time.Text);
                var probe = new TextBlock { Text = time.Text, FontFamily = time.FontFamily, FontSize = time.FontSize };
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Assert.True(time.ActualWidth + 1 >= probe.DesiredSize.Width);
            });
        }
    }
}
