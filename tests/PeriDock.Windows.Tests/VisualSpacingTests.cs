using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckPanelShadow(FrameworkElement root)
    {
        var panelShadow = Assert.Single(Descendants<PanelShadow>(root));
        Assert.False(panelShadow.IsHitTestVisible);
        Assert.InRange(panelShadow.ActualWidth, 429, 431);
        Assert.InRange(panelShadow.ActualHeight, 569, 571);
        var shadow = new PanelShadow();
        var size = new Size(400, 240);
        shadow.Measure(size);
        shadow.Arrange(new Rect(size));
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            int w = (int)(size.Width * scale), h = (int)(size.Height * scale);
            var bmp = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bmp.Render(shadow);
            var data = new byte[w * h * 4];
            bmp.CopyPixels(data, w * 4, 0);
            int Alpha(int x, int y) => data[(y * w + x) * 4 + 3];
            Assert.Equal(0, Alpha(w / 2, h / 2));
            Assert.Equal(0, Alpha(0, 0));
            int edge = (int)(10 * scale) - 1;
            foreach (int opacity in new[] { Alpha(edge, h / 2), Alpha(w - edge - 1, h / 2),
                Alpha(w / 2, edge), Alpha(w / 2, h - edge - 1) })
                Assert.InRange(opacity, 17, 28);
            for (int i = 1; i <= edge; i++)
                Assert.InRange(Alpha(i, h / 2) - Alpha(i - 1, h / 2), 0, 5);
        }
    }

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
                var glyph = Assert.Single(Descendants<System.Windows.Shapes.Path>(icon), p => p.Parent is Canvas);
                var reading = Assert.Single(Descendants<Grid>(group), p => p.Name == "TileReading");
                var label = Assert.Single(Descendants<TextBlock>(reading));
                var bar = Assert.Single(Descendants<Border>(reading), b => b.Name == "MeterFill");
                double clearance = reading.TranslatePoint(new Point(), group).X -
                    icon.TranslatePoint(new Point(icon.ActualWidth, 0), group).X;
                double gap = bar.TranslatePoint(new Point(), reading).Y -
                    label.TranslatePoint(new Point(0, label.ActualHeight), reading).Y;
                // Check the stroke after Viewbox scaling, not just the 24-unit source drawing.
                var drawing = glyph.TransformToAncestor(group).TransformBounds(new Rect(0, 0, 24, 24));
                Assert.InRange(drawing.Width, 16, 18);
                Assert.InRange(glyph.StrokeThickness * drawing.Width / 24, 1.2, 1.4);
                Assert.True(new Rect(0, 0, 24, 24).Contains(glyph.Data.GetRenderBounds(new Pen(glyph.Stroke, glyph.StrokeThickness))));
                Assert.Equal(FontWeights.Normal, label.FontWeight);
                Assert.Equal(TextFormattingMode.Ideal, TextOptions.GetTextFormattingMode(label));
                Assert.Equal(FontNumeralAlignment.Tabular, label.Typography.NumeralAlignment);
                Assert.InRange(clearance, 3, 4);
                Assert.InRange(gap, 1.5, 3);
                Assert.True(group.ActualWidth <= tile.ActualWidth - 2);
                Assert.True(group.ActualHeight <= tile.ActualHeight);
                Assert.Equal(2d, bar.ActualHeight);
                double labelCenter = label.TranslatePoint(new Point(label.ActualWidth / 2, 0), reading).X;
                Assert.InRange(Math.Abs(0.5 * reading.ActualWidth - labelCenter), 0, 0.6);
            }
            foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
                Render(sheet, $"shell-{(compact ? "compact" : "standard")}-{(int)(scale * 100)}",
                    (int)size.Width, (int)size.Height, scale);
        }
    }
}
