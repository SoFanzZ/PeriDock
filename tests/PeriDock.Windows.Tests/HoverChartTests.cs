using System.Windows;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static DeviceCard HoverCard(DateTimeOffset at, int level, bool headphones = false,
        bool charging = false, Origin source = Origin.Gatt, string key = "demo")
    {
        var ep = new Endpoint(new(key, LinkKind.BluetoothLE), headphones ? "测试耳机" : "测试鼠标",
            headphones ? DeviceKind.Headset : DeviceKind.Mouse, LinkState.Online);
        RecordedCell Reading(string part, int percent, BatteryPosition position) =>
            new(new(part, percent, null, source, at, source == Origin.Windows ? null : at,
                charging ? ChargeState.Charging : ChargeState.Discharging, Position: position), at);
        RecordedCell[] cells = headphones ?
            [Reading("left", 89, BatteryPosition.Left), Reading("right", level, BatteryPosition.Right),
                Reading("case", 94, BatteryPosition.Case)] :
            [Reading(Cell.Main, level, BatteryPosition.Unspecified)];
        var channel = new ChannelView(ep, LinkState.Online, Failure.None, cells, cells, false);
        return new("bound-group", ep.Name, new(ShowOnTaskbar: true), channel, [channel], false);
    }

    [Fact]
    public void HoverUsesAllBoundMeasurementsButTheTileMustStillMatchTheLiveChannel()
    {
        var history = new BatteryHistory(null, Now);
        var current = HoverCard(Now, 68);
        var earlier = Now.AddMinutes(-45);
        var before = HoverCard(earlier, 55, charging: true);
        var wired = before.Device with { Key = new("data-cable", LinkKind.Cable) };
        var prefs = new Preferences { Groups = { [wired.Id] = current.Device.Id, [current.Device.Id] = current.Device.Id } };
        prefs.Devices[current.Device.Id] = current.Options;
        history.Observe(DeviceLayout.Cards([before.Active with { Device = wired }], prefs), earlier);
        history.Observe([current], Now);
        var merged = Assert.Single(DeviceLayout.Cards([current.Active], prefs));
        var tile = Assert.Single(TaskbarDevices.Select([merged], false));
        var chart = Assert.IsType<Trend>(Trend.ForHover(history, merged, tile, Now));
        Assert.True(chart.Combined);
        Assert.Equal([LinkKind.Cable, LinkKind.BluetoothLE], chart.PointLinks);
        Assert.Equal(68, chart.CurrentPercent);
        Assert.True(chart.SwitchAt(1));
        Assert.True(chart.Points[1].BreakBefore);
        Assert.Null(Trend.ForHover(history, merged, tile with { HistoryChannel = wired.Id }, Now));
        var split = Assert.Single(DeviceLayout.Cards([current.Active], new()));
        Assert.Null(Trend.ForHover(history, split with { Options = current.Options }, tile, Now));
    }

    [Fact]
    public void HoverRequiresTwoRealSamplesOfTheVisibleChannelAndMatchingPart()
    {
        var record = new BatteryHistory(null, Now);
        var first = HoverCard(Now.AddMinutes(-30), 80);
        var card = HoverCard(Now, 56);
        var tile = Assert.Single(TaskbarDevices.Select([card], false));
        Assert.Null(Trend.ForHover(null, card, tile, Now));
        record.Observe([first], Now.AddMinutes(-30));
        Assert.Null(Trend.ForHover(record, card, tile, Now));
        record.Observe([card], Now);
        var result = Assert.IsType<Trend>(Trend.ForHover(record, card, tile, Now));
        Assert.Equal(2, result.Points.Count);
        Assert.Equal(56, result.CurrentPercent);
        Assert.Null(Trend.ForHover(record, null, tile, Now));
        Assert.Null(Trend.ForHover(record, card with { Options = new(Hidden: true, ShowOnTaskbar: true) }, tile, Now));
        Assert.Null(Trend.ForHover(record, card with { Options = new() }, tile, Now));
        Assert.Null(Trend.ForHover(record, card, tile with { HistoryPart = "other" }, Now));
        Assert.Null(Trend.ForHover(record, card, tile with { Percent = 55 }, Now));
        Assert.Null(Trend.ForHover(record, HoverCard(Now, 56, key: "other-transport"), tile, Now));
        Assert.Null(Trend.ForHover(record, card, tile, Now.AddDays(1)));
        Assert.Null(Trend.ForHover(record, card, tile, Now.AddMinutes(-1)));
        var cached = HoverCard(Now, 56, source: Origin.Windows);
        Assert.Null(Assert.Single(TaskbarDevices.Select([cached], false)).HistoryChannel);
        Assert.Null(Trend.ForHover(record, cached, tile, Now));
        record.SetPaused(true, Now);
        Assert.Null(Trend.ForHover(record, card, tile, Now));
        record.SetPaused(false, Now);
        Assert.Null(Trend.ForHover(record, card, tile, Now));
    }

    [Fact]
    public void ADisconnectedOrClearedChannelNeverConnectsToPriorData()
    {
        var history = new BatteryHistory(null, Now);
        var at = Now.AddMinutes(-20);
        var card = HoverCard(Now, 18, true);
        var tile = Assert.Single(TaskbarDevices.Select([card], false));
        history.Observe([HoverCard(at, 60, true)], at);
        history.Observe([], Now.AddMinutes(-15));
        history.Observe([card], Now);
        var trend = Assert.IsType<Trend>(Trend.ForHover(history, card, tile, Now));
        Assert.Equal("right", trend.Part);
        Assert.Null(Trend.ForHover(history, card, tile with { Position = BatteryPosition.Left }, Now));
        Assert.True(trend.Points[^1].BreakBefore);
        Assert.Equal(60, trend.Points[0].Percent);
        Assert.Equal(18, trend.Points[^1].Percent);
        Assert.Null(Trend.ForHover(history, card with { Active = card.Active with { State = LinkState.Offline } }, tile, Now));
        Assert.Equal(3, history.ClearDevice(card, new(), Now));
        Assert.Null(Trend.ForHover(history, card, tile, Now));
    }

    private static void CheckHoverCharts()
    {
        var detail = new TaskbarDetail();
        foreach (bool headphones in new[] { false, true })
        {
            var history = new BatteryHistory(null, Now);
            DeviceCard? last = null;
            for (int step = 0; step <= 96; step++)
            {
                var time = Now.AddMinutes((step - 96) * 15);
                if (step is > 34 and < 46) continue;
                bool charging = step is >= 60 and < 69;
                int percentage = step switch { < 60 => 83 - step, < 69 => 24 + (step - 60) * 7, _ => 86 - (step - 69) * 2 };
                last = HoverCard(time, percentage, headphones, charging);
                history.Observe([last], time);
            }
            var item = Assert.Single(TaskbarDevices.Select([last!], false));
            var trend = Assert.IsType<Trend>(Trend.ForHover(history, last, item, Now));
            Assert.Contains(trend.Points, p => p.BreakBefore && p.Phase == Phase.Discharging);
            var palette = ThemePalette.For(headphones ? ColorTheme.Graphite : ColorTheme.Chestnut);
            detail.Display(item, palette, headphones, trend);
            var height = TaskbarDetail.HeightFor(item, true);
            var width = TaskbarLayout.DetailWidth;
            detail.Measure(new Size(width, height));
            detail.Arrange(new Rect(0, 0, width, height));
            detail.UpdateLayout();
            Assert.Same(trend, detail.TrendPlot.Data);
            Assert.Equal(24, detail.DeviceIcon.ActualWidth);
            Assert.Equal(24, detail.DeviceIcon.ActualHeight);
            Assert.False(detail.TrendPlot.Focusable);
            Assert.InRange(detail.TrendPlot.ActualHeight, 42, 60);
            Assert.Contains("近 24 小时", detail.TrendTitle.Text);
            Assert.True(detail.TrendPlot.TranslatePoint(new Point(0, detail.TrendPlot.ActualHeight), detail).Y < height - 24);
            if (headphones) Assert.Contains("右耳", detail.TrendTitle.Text);
            Render(detail, headphones ? "hover-trend-ear" : "hover-trend", width, height, 2);
            detail.DisplayOverflow([item], 0, 0, palette, false);
            Assert.Null(detail.TrendPlot.Data);
            detail.Display(item, palette, false);
            Assert.Equal(Visibility.Collapsed, detail.TrendPanel.Visibility);
            Assert.Empty(detail.TrendRange.Text);
            Assert.Empty(detail.OverflowItems.Children);
            detail.Display(item, palette, false, trend);
            detail.ReleaseContent();
            Assert.Null(detail.TrendPlot.Data);
            Assert.Null(detail.PartItems.ItemsSource);
            Assert.Empty(detail.DeviceTitle.Text);
        }
    }
}
