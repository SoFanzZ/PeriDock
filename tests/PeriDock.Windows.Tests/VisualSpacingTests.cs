using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckShellSpacing()
    {
        // Include an unmarked three-digit reading. A reported 100% on its own has no full mark.
        TaskbarDevice[] samples =
        [
            new("k", "键盘", DeviceKind.Keyboard, 100, ChargeState.Unknown, false, false, LinkKind.BluetoothLE),
            new("m", "鼠标", DeviceKind.Mouse, 67, ChargeState.Discharging, false, false, LinkKind.Receiver, 0x00AC9B),
            new("h", "耳机", DeviceKind.Headset, 9, ChargeState.Discharging, true, true, LinkKind.Bluetooth),
            new("d", "其他", DeviceKind.Receiver, 82, ChargeState.Charging, false, false, LinkKind.Receiver)
        ];
        var theme = ThemePalette.For(ColorTheme.Chestnut);
        foreach (bool compact in new[] { false, true })
        {
            int width = (compact ? TaskbarLayout.CompactWidth : TaskbarLayout.TileWidth) * samples.Length;
            int height = compact ? 28 : 40;
            var sheet = new StackPanel();
            foreach (var background in new[] { 0x3F3B39, 0xEFF2F6 })
            {
                var strip = new TaskbarStrip();
                var placement = TaskbarLayout.Fit(new(0, 0, width, height), 96, samples.Length)!.Value;
                strip.Display(samples, placement, theme, TaskbarInk.ForBackground(background));
                sheet.Children.Add(new Border
                {
                    Child = strip, Background = new SolidColorBrush(TaskbarInk.FromRgb(background)),
                    Height = height, Padding = new Thickness(8, 0, 8, 0)
                });
            }
            var size = new Size(width + 16, height * 2);
            sheet.Measure(size);
            sheet.Arrange(new Rect(size));
            sheet.UpdateLayout();
            var groups = Descendants<StackPanel>(sheet).Where(p => p.Name == "TileContent").ToArray();
            Assert.Equal(samples.Length * 2, groups.Length);
            foreach (var group in groups)
            {
                var tile = Assert.IsType<Grid>(group.Parent);
                var icon = Assert.Single(Descendants<StackPanel>(group), p => p.Name == "TileIcon");
                var reading = Assert.Single(Descendants<Grid>(group), p => p.Name == "TileReading");
                var label = Assert.Single(Descendants<TextBlock>(reading));
                var bar = Assert.Single(Descendants<Border>(reading), b => b.Name == "MeterFill");
                double clearance = reading.TranslatePoint(new Point(), group).X -
                    icon.TranslatePoint(new Point(icon.ActualWidth, 0), group).X;
                double gap = bar.TranslatePoint(new Point(), reading).Y -
                    label.TranslatePoint(new Point(0, label.ActualHeight), reading).Y;
                Assert.InRange(clearance, 3, 7);
                Assert.InRange(gap, 1.5, 3);
                Assert.True(group.ActualWidth <= tile.ActualWidth - 2);
                Assert.True(group.ActualHeight <= tile.ActualHeight);
                Assert.Equal(2d, bar.ActualHeight);
                double labelCenter = label.TranslatePoint(new Point(label.ActualWidth / 2, 0), reading).X;
                Assert.InRange(Math.Abs(0.5 * reading.ActualWidth - labelCenter), 0, 0.6);
            }
            foreach (double scale in new[] { 1, 1.5, 2 })
                Render(sheet, $"shell-{(compact ? "compact" : "standard")}-{(int)(scale * 100)}",
                    (int)size.Width, (int)size.Height, scale);
        }
    }
}
