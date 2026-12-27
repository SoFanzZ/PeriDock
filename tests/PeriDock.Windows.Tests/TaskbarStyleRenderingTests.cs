using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using ShapePath = System.Windows.Shapes.Path;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void RingSweepsClockwiseFromMidnightAndPreservesZeroAndNearlyFull()
    {
        Assert.True(TaskbarRing.Arc(0).IsEmpty());
        Assert.IsType<EllipseGeometry>(TaskbarRing.Arc(100));
        for (int n = 1; n < 100; n++)
        {
            var arc = Assert.IsType<StreamGeometry>(TaskbarRing.Arc(n));
            Assert.True(arc.IsFrozen);
            var path = PathGeometry.CreateFromGeometry(arc);
            path.GetPointAtFractionLength(0, out var start, out _);
            path.GetPointAtFractionLength(1, out var end, out _);
            Assert.InRange(start.X, 14, 15.26);
            Assert.InRange(start.Y, 1.24, 1.32);
            double angle = Math.Atan2(end.X - 14, 14 - end.Y);
            if (angle < 0) angle += Math.Tau;
            double cap = TaskbarRing.Cap(n) == PenLineCap.Round ? 1.25 / 12.75 : 0;
            Assert.Equal(n * Math.Tau / 100, angle + cap, 4);
            path.GetPointAtFractionLength(0.5, out var middle, out _);
            Assert.Equal(14 + 12.75 * Math.Sin(n * Math.PI / 100), middle.X, 2);
            Assert.Equal(14 - 12.75 * Math.Cos(n * Math.PI / 100), middle.Y, 2);
        }
    }

    private static void CheckNonPercentageTiles()
    {
        var palette = ThemePalette.For(ColorTheme.Graphite);
        TaskbarDevice pad = new("one", "模拟手柄", DeviceKind.Gamepad, null, ChargeState.NotCharging,
            false, false, LinkKind.GamepadWireless) { Tier = BatteryTier.Low };
        TaskbarDevice mouse = new("two", "模拟鼠标", DeviceKind.Mouse, null, ChargeState.Unknown,
            false, false, LinkKind.Receiver) { Volts = 3.72m };
        var stepped = pad with { Id = "three", Tier = BatteryTier.Medium, Steps = new(2, 5) };
        var charge = pad with { Id = "four", Tier = null, Charge = ChargeState.Charging };
        foreach (bool digits in new[] { true, false })
        foreach (bool compact in new[] { true, false })
        {
            var strip = new TaskbarStrip();
            var fit = TaskbarLayout.Fit(new(0, 0, 420, compact ? 28 : 40), 96, 4,
                new(Style: TaskbarStyle.Ring, ShowPercentage: digits))!.Value;
            strip.Display([pad, mouse, stepped, charge], fit, palette);
            var size = new Size(fit.Bounds.Width, fit.Bounds.Height);
            strip.Measure(size);
            strip.Arrange(new Rect(size));
            strip.UpdateLayout();
            var text = Descendants<TextBlock>(strip).Where(t => t.ActualWidth > 0).Select(t => t.Text).ToList();
            Assert.Contains("低", text);
            Assert.Contains(digits ? "3.72V" : "V", text);
            Assert.Contains(digits ? "2/5" : "中", text);
            Assert.DoesNotContain(text, t => t.Contains('%'));
            Assert.DoesNotContain(Descendants<ShapePath>(strip), p => p.Name == "RingFill" && p.ActualWidth > 0);
            Assert.DoesNotContain(Descendants<Border>(strip), b => b.Name == "MeterFill" && b.ActualWidth > 0);
            foreach (var group in Descendants<StackPanel>(strip).Where(p => p.Name == "TileContent"))
                Assert.InRange(group.ActualWidth, 1, fit.ItemWidth);
            Render(strip, $"levels-{digits}-{compact}", fit.Bounds.Width, fit.Bounds.Height, 3);
        }
        var detail = new TaskbarDetail();
        detail.Display(mouse, palette, false);
        detail.Measure(new Size(284, 120));
        detail.Arrange(new Rect(0, 0, 284, 120));
        detail.UpdateLayout();
        Assert.Equal("3.72 V", detail.Percentage.Text);
        Assert.Equal(Visibility.Collapsed, detail.PercentGauge.Visibility);
        Render(detail, "voltage", 284, 120, 2);
        detail.Display(charge, palette, false);
        detail.Measure(new Size(284, 120));
        detail.Arrange(new Rect(0, 0, 284, 120));
        detail.UpdateLayout();
        Assert.Equal("充电中", detail.Percentage.Text);
        Assert.Equal(Visibility.Collapsed, detail.PercentGauge.Visibility);
        Assert.Equal("电源状态", detail.RawLabel.Text);
        Render(detail, "charge-only", 284, 120, 2);
        detail.Display(pad, palette, true);
        Assert.Equal("低", detail.Percentage.Text);
        Assert.Equal("电量档位", detail.RawLabel.Text);
        detail.Display(pad with { Percent = 30, Tier = null }, palette, true);
        Assert.Equal(Visibility.Visible, detail.PercentGauge.Visibility);
        Assert.Equal(Visibility.Collapsed, detail.RawLabel.Visibility);
    }

    private static void CheckTaskbarStyles()
    {
        TaskbarDevice[] samples =
        [
            new("m", "鼠标", DeviceKind.Mouse, 65, ChargeState.Discharging, false, false, LinkKind.Receiver, 0x0EA5E9),
            new("k", "键盘", DeviceKind.Keyboard, 100, ChargeState.Unknown, false, false, LinkKind.BluetoothLE, 0xA16BFA),
            new("h", "耳机", DeviceKind.Headset, 12, ChargeState.Unknown, true, false, LinkKind.Bluetooth, 0xF5A623)
        ];
        var palette = ThemePalette.For(ColorTheme.Chestnut);
        foreach (bool compact in new[] { false, true })
        {
            int barHeight = compact ? 30 : 40;
            const int columnWidth = 248;
            var sheet = new StackPanel();
            foreach (var style in new[] { TaskbarStyle.Ring, TaskbarStyle.Bar })
            foreach (int background in new[] { 0x25272F, 0xEEF1F5 })
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal,
                    Background = new SolidColorBrush(TaskbarInk.FromRgb(background)), Height = barHeight };
                sheet.Children.Add(row);
                foreach (bool digits in new[] { true, false })
                {
                    var layout = TaskbarLayout.Fit(new(0, 0, columnWidth, barHeight), 96, samples.Length,
                        new(Style: style, ShowPercentage: digits))!.Value;
                    var strip = new TaskbarStrip { HorizontalAlignment = HorizontalAlignment.Center };
                    strip.Display(samples, layout, palette, TaskbarInk.ForBackground(background));
                    row.Children.Add(new Border { Child = strip, Width = columnWidth });
                }
            }
            var size = new Size(columnWidth * 2, barHeight * 4);
            sheet.Measure(size);
            sheet.Arrange(new Rect(size));
            sheet.UpdateLayout();
            var strips = Descendants<TaskbarStrip>(sheet).ToArray();
            Assert.Equal(8, strips.Length);
            for (int i = 0; i < strips.Length; ++i)
                AssertStyle(strips[i], samples, i < 4, i % 2 == 0);
            foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
                Render(sheet, $"meters-{(compact ? "compact" : "regular")}-{(int)(scale * 100)}",
                    (int)size.Width, (int)size.Height, scale);
        }

        // Use one live strip so a same-width style switch cannot leave an old meter visible.
        TaskbarDevice[] marked =
        [
            samples[0] with { Percent = 0, Low = true, Critical = true },
            samples[1] with { Charge = ChargeState.Full },
            samples[1] with { Id = "other", Charge = ChargeState.Charging }
        ];
        var live = new TaskbarStrip();
        foreach (int height in new[] { 40, 30 })
        foreach (bool digits in new[] { false, true })
        foreach (var style in new[] { TaskbarStyle.Bar, TaskbarStyle.Ring })
        {
            var placement = TaskbarLayout.Fit(new(0, 0, 260, height), 96, marked.Length,
                new(Style: style, ShowPercentage: digits))!.Value;
            live.Display(marked, placement, palette);
            var size = new Size(placement.Bounds.Width, placement.Bounds.Height);
            live.Measure(size);
            live.Arrange(new Rect(size));
            live.UpdateLayout();
            AssertStyle(live, marked, style == TaskbarStyle.Ring, digits);
            Assert.Contains(Descendants<TextBlock>(live), t => t.Text == "#2");
            Assert.Contains(Descendants<TextBlock>(live), t => t.Text == "#3");
        }
    }

    private static void AssertStyle(TaskbarStrip strip, TaskbarDevice[] devices, bool ring, bool digits)
    {
        var groups = Descendants<StackPanel>(strip).Where(p => p.Name == "TileContent").ToArray();
        Assert.Equal(devices.Length, groups.Length);
        for (int i = 0; i < groups.Length; i++)
        {
            var group = groups[i];
            var grid = Assert.IsType<Grid>(group.Parent);
            var sample = devices[i];
            var arc = Assert.Single(Descendants<ShapePath>(group), p => p.Name == "RingFill");
            var glyph = Assert.Single(Descendants<ShapePath>(group), p => p.Parent is Canvas);
            var meter = Assert.Single(Descendants<Border>(group), b => b.Name == "MeterFill");
            Assert.Equal(ring, arc.ActualWidth > 0);
            Assert.Equal(!ring, meter.ActualWidth > 0);
            if (ring)
            {
                Assert.Same(glyph.Stroke, arc.Stroke);
                Assert.Equal(sample.Percent == 0, arc.Data.IsEmpty());
                Assert.Equal(sample.Percent == 100, arc.Data is EllipseGeometry);
            }
            else if (!digits)
            {
                Assert.True(meter.TranslatePoint(default, group).Y >= glyph.TranslatePoint(new Point(0, 24), group).Y);
            }
            var reading = $"{sample.Percent}%";
            Assert.Contains(reading, AutomationProperties.GetName(grid), StringComparison.Ordinal);
            Assert.Equal(digits, Descendants<TextBlock>(group).Any(t => t.Text == reading && t.ActualWidth > 0));
            var marks = Descendants<ShapePath>(group).Where(p => p.Name.EndsWith("Mark", StringComparison.Ordinal) &&
                p.Visibility == Visibility.Visible).Select(p => p.Name).ToList();
            if (sample.Charging) Assert.Equal("BoltMark", Assert.Single(marks));
            else if (sample.Full) Assert.Equal("FullMark", Assert.Single(marks));
            else if (sample.Warning) Assert.Equal("WarningMark", Assert.Single(marks));
            else Assert.Empty(marks);
            Assert.InRange(group.TranslatePoint(default, grid).X, 0, grid.Width);
            Assert.InRange(group.TranslatePoint(new Point(group.ActualWidth, 0), grid).X, 0, grid.Width);
            Assert.InRange(group.ActualHeight, 0, grid.ActualHeight);
            if (!digits)
                Assert.InRange(glyph.TranslatePoint(new Point(12, 12), grid).X, grid.Width / 2 - 0.6, grid.Width / 2 + 0.6);
        }
    }
}
