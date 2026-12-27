using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    // A wrapping caption uses the actual text width instead of stretching
    // to fill the card. Measure the text with the same font at each DPI.
    private static void AssertUnclippedCaption(TextBlock caption)
    {
        var probe = new TextBlock { Text = caption.Text, FontFamily = caption.FontFamily, FontSize = caption.FontSize };
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Assert.True(caption.ActualWidth + 1 >= probe.DesiredSize.Width, caption.Text);
        Assert.True(caption.ActualHeight + 1 >= probe.DesiredSize.Height, caption.Text);
    }

    private static void CheckCardEstimates(MainWindow window, PanelViewModel vm, DeviceCard keyboard, DeviceCard earbuds,
        Action<string, double, int> layout)
    {
        static DeviceCard WithCells(DeviceCard card, params RecordedCell[] cells)
        {
            var active = card.Active with { Current = cells, Last = cells };
            return card with { Active = active, Channels = [active] };
        }
        var book = new BatteryHistory(null, Now);
        for (int i = 8; i >= 0; i--)
        {
            var at = Now.AddMinutes(-15 * i);
            RecordedCell Sample(string part, int percent, BatteryPosition position = BatteryPosition.Unspecified) =>
                new(new(part, percent, null, Origin.Gatt, at, at, ChargeState.Discharging, Position: position), at);
            keyboard = WithCells(keyboard, Sample(Cell.Main, 60 + i));
            earbuds = WithCells(earbuds, Sample("left", 66, BatteryPosition.Left),
                Sample("right", 12 + i, BatteryPosition.Right));
            book.Observe([keyboard, earbuds], at);
        }
        vm.SetHistory(book, true, 7);
        vm.Display([earbuds, keyboard], Now, false);
        TextBlock[] Labels() => Descendants<TextBlock>(window.DeviceList).Where(t => t.Name == "RuntimeEstimate").ToArray();
        foreach (var width in new[] { 430, 345 })
        {
            layout($"home-estimates-{width}", 2, width);
            var labels = Labels();
            Assert.Equal(2, labels.Length);
            Assert.Contains(labels, l => l.Text == "右耳预计可用 3 小时");
            Assert.Contains(labels, l => l.Text == "预计可用 15 小时");
            Assert.All(labels, label =>
            {
                Assert.Equal(Visibility.Visible, label.Visibility);
                AssertUnclippedCaption(label);
                Assert.Contains(label.Text, Assert.IsType<DeviceRow>(label.DataContext).AccessibleName);
            });
        }
        var ranges = new BatteryHistory(null, Now);
        foreach (var end in new[] { Now.AddDays(-2), Now })
            for (int i = 8; i >= 0; i--)
            {
                var at = end.AddMinutes(-15 * i);
                int level = (end == Now ? 50 : 75) + (i + 1) / 2 * 5;
                keyboard = WithCells(keyboard, new RecordedCell(new(Cell.Main, level, null, Origin.Gatt, at, at,
                    ChargeState.Discharging), at));
                if (end == Now && i <= 4)
                {
                    earbuds = WithCells(earbuds, new RecordedCell(new("right", 80 - i * 5, null, Origin.Gatt, at, at,
                        ChargeState.Charging, Position: BatteryPosition.Right), at));
                    ranges.Observe([keyboard, earbuds], at);
                }
                else ranges.Observe([keyboard], at);
            }
        vm.SetHistory(ranges, true, 7);
        vm.Display([earbuds, keyboard], Now, false);
        foreach (var width in new[] { 430, 345 })
        {
            layout($"home-forecast-{width}", 2, width);
            var labels = Labels();
            Assert.Contains(labels, l => l.Text == "右耳预计 60–75 分钟充满");
            Assert.Contains(labels, l => l.Text == "预计可用 4.5–5.5 小时");
            Assert.All(labels, label =>
            {
                Assert.Equal(Visibility.Visible, label.Visibility);
                AssertUnclippedCaption(label);
                Assert.Contains(label.Text, Assert.IsType<DeviceRow>(label.DataContext).AccessibleName);
            });
        }
        vm.SetHistory(null, false, 7);
        layout("home-estimates-disabled", 2, 430);
        Assert.All(Labels(), l => Assert.Equal(Visibility.Collapsed, l.Visibility));
    }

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
                AssertUnclippedCaption(time);
            });
        }
    }
}
