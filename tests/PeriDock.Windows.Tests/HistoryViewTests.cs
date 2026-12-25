using System.Windows;
using System.Windows.Media;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckHistoryChart(DependencyObject section)
    {
        var chart = Assert.Single(Descendants<HistoryChart>(section));
        var drawing = VisualTreeHelper.GetDrawing(chart);
        Assert.NotNull(drawing);
        var area = Assert.Single(drawing.Children.OfType<GeometryDrawing>(), layer => layer.Brush is LinearGradientBrush);
        // Probe well inside each interval of the 24-hour fixture, below the lowest sample.
        // Geometry hit testing avoids assumptions about antialiasing, DPI or theme colors.
        bool Filled(double hoursAgo) => area.Geometry.FillContains(
            new Point(chart.ActualWidth * (1 - hoursAgo / 24), chart.ActualHeight * 0.75));
        Assert.False(Filled(20));   // No samples yet
        Assert.True(Filled(10));    // Discharge
        Assert.False(Filled(7.5));  // Charging
        Assert.False(Filled(5.75)); // Disconnected
        Assert.True(Filled(3));     // Discharge after reconnecting
        void Hover(double hoursAgo) => chart.InspectAt(6 + (chart.ActualWidth - 12) * (1 - hoursAgo / 24));
        Hover(20);
        Assert.Empty(chart.Inspection);
        Hover(5.75);
        Assert.Empty(chart.Inspection);
        Hover(7.5);
        Assert.Contains("充电", chart.Inspection);
        Assert.Contains("82%", chart.Inspection);
        Assert.True(chart.Step(Key.Home));
        Assert.Contains("72%", chart.Inspection);
        Assert.True(chart.Step(Key.Right));
        Assert.Contains("68%", chart.Inspection);
        Assert.True(chart.Step(Key.End));
        Assert.Contains("50%", chart.Inspection);
        Assert.True(chart.Step(Key.Left));
        Assert.Contains("53%", chart.Inspection);
        Assert.False(chart.Step(Key.Tab));
    }
}

// In-memory view fixtures. They do not connect to devices, load preferences or write history.
public sealed class HistoryViewTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(60);
    private static readonly Endpoint Mouse = new(new("history-view-test", LinkKind.Receiver),
        "测试鼠标", DeviceKind.Mouse, LinkState.Online);

    private static DeviceCard Card(DateTimeOffset at, int level, ChargeState phase = ChargeState.Discharging,
        Origin source = Origin.VendorHid)
    {
        var sample = new RecordedCell(new(Cell.Main, level, null, source, at, at, phase), at);
        var view = new ChannelView(Mouse, LinkState.Online, Failure.None, [sample], [sample], false);
        return new(Mouse.Id, Mouse.Name, new(), view, [view], false);
    }

    [Fact]
    public void OpeningDetailsDoesNotStartRecordingAndOfflineDevicesNeverShowHistory()
    {
        var vm = new PanelViewModel();
        var card = Card(Now, 38);
        var calls = new List<string>();
        vm.Requested += (action, _) => calls.Add(action);
        vm.Display([card], Now, false);
        vm.Open(card.Id);
        Assert.True(vm.ShowHistoryOffer);
        Assert.False(vm.ShowHistory);
        Assert.Empty(calls);
        vm.HistoryToggle = true;
        Assert.Equal("history", Assert.Single(calls));
        var history = new BatteryHistory(null, Now);
        history.Observe([card], Now);
        vm.SetHistory(history, true, 7);
        Assert.False(vm.ShowHistoryOffer);
        Assert.Equal("38%", vm.Chart!.CurrentLabel);
        Assert.Equal("—", vm.Chart.ChangeLabel);
        vm.SetPaused(true);
        Assert.Null(vm.Chart);
        vm.SetPaused(false);
        var offline = card.Active with { State = LinkState.Offline, Current = [] };
        vm.Display([card with { Active = offline, Channels = [offline] }], Now, false);
        Assert.Null(vm.Chart);
        vm.SetHistory(null, false, 7);
        Assert.False(vm.ShowHistoryOffer);
    }

    [Fact]
    public void PeriodSelectionNeverExtendsRetentionAndShorteningNeedsConsent()
    {
        var vm = new PanelViewModel();
        var history = new BatteryHistory(null, Now);
        foreach (int age in new[] { 21, 5, 0 })
        {
            var at = Now.AddDays(-age);
            history.Observe([Card(at, 40 + age)], at, 30);
        }
        vm.Display([Card(Now, 40)], Now, false);
        vm.Open(Mouse.Id);
        vm.SetHistory(history, true, 30);
        Assert.Equal(30, vm.RetentionDays);
        Assert.Single(vm.Chart!.Points);
        vm.ChangeTrend(false);
        Assert.Equal(7, vm.Chart.Days);
        Assert.Equal(2, vm.Chart.Points.Count);
        vm.HistoryRangeIndex = 2;
        Assert.Equal(30, vm.Chart.Days);
        Assert.Equal("3 条记录", vm.Chart.CountLabel);
        Assert.Equal("40%", vm.Chart.MinimumLabel);
        Assert.Equal("61%", vm.Chart.MaximumLabel);
        Assert.Equal("-21 点", vm.Chart.ChangeLabel);
        Assert.False(vm.ConfirmHistoryChange(true, 7, _ => false));
        Assert.Equal(30, vm.Chart.Days);
        Assert.True(vm.ConfirmHistoryChange(true, 7, message => message.Contains("7 天", StringComparison.Ordinal)));
        vm.SetHistory(history, true, 7);
        Assert.Equal(7, vm.RetentionDays);
        vm.HistoryRangeIndex = 2;
        Assert.Equal(7, vm.Chart.Days);
        Assert.Contains("设置", vm.HistoryRangeHint);
        vm.SetHistory(history, true, 1);
        Assert.Equal(1, vm.RetentionDays);
        vm.ChangeTrend(false);
        Assert.Equal(1, vm.Chart.Days);
    }

    [Fact]
    public void EstimateRequiresAnUninterruptedDischargeAndCurrentDirectReading()
    {
        var history = new BatteryHistory(null, Now);
        for (int i = 0; i <= 8; i++)
        {
            var at = Now.AddMinutes((i - 8) * 15);
            history.Observe([Card(at, 80 - i)], at);
        }
        Trend Create(DeviceCard card) => Trend.Create(history, new DeviceRow(card, Now), Now, 0, false);
        Assert.Contains("18 小时", Create(Card(Now, 72)).Caption);
        Assert.Contains("充电", Create(Card(Now, 72, ChargeState.Charging)).Caption);
        var cached = Create(Card(Now, 72, source: Origin.Windows));
        Assert.True(cached.HasSamples);
        Assert.Null(cached.CurrentPercent);
        Assert.DoesNotContain("预计", cached.Caption);
        history.Observe([], Now);
        var reconnected = Card(Now.AddMinutes(15), 70);
        history.Observe([reconnected], Now.AddMinutes(15));
        var next = Trend.Create(history, new(reconnected, Now.AddMinutes(15)), Now.AddMinutes(15), 0, false);
        Assert.True(next.Points[^1].BreakBefore);
        Assert.DoesNotContain("预计", next.Caption);
    }
}
