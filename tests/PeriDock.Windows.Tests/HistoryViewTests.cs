using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static void CheckHistoryConnections(PanelViewModel vm, DeviceDetails details, Action<string, double, int> layout)
    {
        var original = vm.Rows.Select(x => x.Card).ToArray();
        var current = vm.Selected!.Card;
        vm.Alias = current.Options.Alias ?? "";
        Assert.False(vm.HasDraft);
        var cable = current.Device with { Key = new("history-cable", LinkKind.Cable) };
        var settings = new Preferences { Groups = { [cable.Id] = current.Id } };
        var history = new BatteryHistory(null, Now);
        for (int i = 0; i < 12; i++)
        {
            var at = Now.AddMinutes((i - 17) * 30);
            var cell = new RecordedCell(new(Cell.Main, 30 + i * 5, null, Origin.VendorHid, at, at, ChargeState.Charging), at);
            var route = new ChannelView(cable, LinkState.Online, Failure.None, [cell], [cell], false);
            history.Observe(DeviceLayout.Cards([route], settings), at);
        }
        var bound = DeviceLayout.Cards([current.Active], settings);
        history.Observe(bound, Now);
        vm.Display(bound, Now, false);
        vm.SetHistory(history, true, 7);
        vm.HistoryRangeIndex = 0;
        details.DetailsScroll.ScrollToTop();
        layout("history-live-link", 1, 345);
        Assert.Equal(3, details.HistoryConnectionPicker.Items.Count);
        Assert.Equal(Trend.CombinedKey, details.HistoryConnectionPicker.SelectedValue);
        Assert.True(vm.Chart!.Combined);
        Assert.Equal("50%", details.CurrentLevel.Text);
        Assert.Equal("当前 · 2.4G", details.LiveSource.Text);
        Assert.Equal(13, vm.Chart.Points.Count);
        Assert.Equal(Visibility.Visible, details.ChargeSummary.Visibility);
        Assert.NotEmpty(details.ChargeSummary.Text);
        Assert.True(details.ChargeSummary.ActualWidth <= details.HistorySection.ActualWidth);
        Assert.True(details.Plot.Step(Key.Home));
        Assert.Contains("有线", details.Plot.Inspection);
        layout("history-combined-inspection", 1, 345);
        details.HistoryConnectionPicker.SetCurrentValue(ComboBox.SelectedValueProperty, cable.Id);
        layout("history-former-link", 1, 345);
        Assert.Empty(details.Plot.Inspection);
        Assert.True(vm.Chart!.Archived);
        Assert.Equal("末次采样时正在充电", vm.Chart.Statistics);
        Assert.Equal("85%", details.CurrentLevel.Text);
        Assert.Equal("50%", vm.Selected.Value);
        Assert.Equal("当前 · 2.4G", details.LiveSource.Text);
        Assert.True(details.LiveSource.ActualWidth > 50);
        Assert.Equal("有线 · 末次记录", vm.Chart.Heading);
        Assert.Contains("历史", System.Windows.Automation.AutomationProperties.GetName(details.Plot));
        details.CompareHistory.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        layout("timeline-open", 1, 345);
        layout("timeline", 1, 345);
        Assert.True(vm.ShowTimeline);
        Assert.Equal(Visibility.Collapsed, details.SingleChart.Visibility);
        Assert.Equal("当前 · 2.4G", details.LiveSource.Text);
        var plots = Descendants<HistoryChart>(details.TimelinePanel).ToArray();
        Assert.Equal(2, plots.Length);
        Assert.All(plots, x => Assert.InRange(x.ActualWidth, 220, 345));
        var former = plots.Single(x => x.Data?.Connection == LinkKind.Cable);
        Assert.True(former.Step(Key.End));
        Assert.Contains("85%", former.Inspection);
        layout("timeline-inspection", 1, 345);
        var lastLine = Descendants<TextBlock>(details.TimelinePanel).Single(x => x.Text.StartsWith("各行电量", StringComparison.Ordinal));
        Assert.True(lastLine.TranslatePoint(new Point(0, lastLine.ActualHeight), details.TimelinePanel).Y <=
            details.TimelinePanel.ActualHeight + 1);
        Assert.True(plots.Last().TranslatePoint(new Point(0, plots.Last().ActualHeight), details.TimelinePanel).Y <
            lastLine.TranslatePoint(default, details.TimelinePanel).Y);
        details.CompareHistory.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        layout("timeline-dismiss", 1, 345);
        Assert.False(vm.ShowTimeline);
        Assert.Equal(cable.Id, vm.Chart.ChannelId);
        details.HistoryConnectionPicker.SetCurrentValue(ComboBox.SelectedValueProperty, current.Device.Id);
        layout("history-live-again", 1, 430);
        Assert.False(vm.Chart!.Archived);
        Assert.Equal("50%", details.CurrentLevel.Text);
        Assert.Empty(details.LiveSource.Text);
        vm.HistoryRangeIndex = 1;
        vm.Display(original, Now, false);
    }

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
public sealed partial class HistoryViewTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(60);
    private static readonly Endpoint Mouse = new(new("history-view-test", LinkKind.Receiver),
        "测试鼠标", DeviceKind.Mouse, LinkState.Online);

    [Theory]
    [InlineData("95,95,90,90,85,80,75,75,75", EstimateStatus.Coarse)]
    [InlineData("95,94,94,93,92,79,78,77,77", EstimateStatus.Unsteady)]
    [InlineData("95,94,94,93,92,91,90,88,87", EstimateStatus.Available)]
    public void SignificantJumpsQualifyAContinuousRunWithoutAssertingFirmwarePrecision(string raw, EstimateStatus expected)
    {
        var levels = raw.Split(',').Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var book = new BatteryHistory(null, Now);
        for (int i = 0; i < levels.Length; i++)
        {
            var at = Now.AddMinutes((i - levels.Length + 1) * 15);
            book.Observe([Card(at, levels[i])], at);
        }
        var row = new DeviceRow(Card(Now, levels[^1]), Now, book);
        var trend = Trend.Create(book, row, Now);
        Assert.Equal(expected == EstimateStatus.Available, row.RuntimeEstimate.Length > 0);
        Assert.Equal(expected, trend.Analysis.Status);
        Assert.Equal(levels[^1], trend.CurrentPercent);
        Assert.Equal(expected == EstimateStatus.Available, trend.Analysis.Remaining != null);
        Assert.Equal(expected == EstimateStatus.Available, trend.Analysis.PointsPerHour != null);
        if (expected == EstimateStatus.Coarse) Assert.Contains("每次至少 5 点", trend.Caption);
        if (expected == EstimateStatus.Unsteady) Assert.Contains("单次跳变", trend.Caption);
        Assert.DoesNotContain("精度", trend.Caption);
    }

    private static DeviceCard Card(DateTimeOffset at, int level, ChargeState phase = ChargeState.Discharging,
        Origin source = Origin.VendorHid)
    {
        var sample = new RecordedCell(new(Cell.Main, level, null, source, at, at, phase), at);
        var view = new ChannelView(Mouse, LinkState.Online, Failure.None, [sample], [sample], false);
        return new(Mouse.Id, Mouse.Name, new(), view, [view], false);
    }

    private static BatteryHistory MeasuredRun(int level = 60, int minutes = 15, int drops = 8)
    {
        var book = new BatteryHistory(null, Now);
        for (int i = 8; i >= 0; i--)
        {
            var at = Now.AddMinutes(-minutes * i);
            book.Observe([Card(at, level + Math.Min(i, drops))], at);
        }
        return book;
    }

    [Theory]
    [InlineData(1, 15, 8, "15 分钟")]
    [InlineData(60, 15, 8, "15 小时")]
    [InlineData(72, 30, 6, "2 天")]
    public void HomeAndHistoryUseTheSameDuration(int level, int minutes, int drops, string expected)
    {
        var book = MeasuredRun(level, minutes, drops);
        var row = new DeviceRow(Card(Now, level), Now, book);
        Assert.Equal("预计可用 " + expected, row.RuntimeEstimate);
        Assert.Contains(expected, Trend.Create(book, row, Now).Caption);
    }

    [Fact]
    public void CardEstimateTracksTheLiveChannelWithoutWaitingForNavigationOrAnotherReading()
    {
        var book = MeasuredRun();
        var vm = new PanelViewModel();
        var card = Card(Now, 60);
        vm.Display([card], Now, false);
        var row = Assert.Single(vm.Rows);
        var changes = new List<string?>();
        row.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.Empty(row.RuntimeEstimate);
        vm.SetHistory(book, true, 7);
        Assert.Equal("预计可用 15 小时", row.RuntimeEstimate);
        Assert.Contains(nameof(DeviceRow.RuntimeEstimate), changes);
        Assert.Contains(nameof(DeviceRow.AccessibleName), changes);
        Assert.Contains(row.RuntimeEstimate, row.AccessibleName);
        vm.Open(row.Id);
        Assert.Contains("15 小时", vm.Chart!.Caption);
        vm.HistoryRangeIndex = 1;
        Assert.Null(vm.Chart.Analysis.Remaining);
        vm.Navigate();
        Assert.Equal("预计可用 15 小时", row.RuntimeEstimate);
        changes.Clear();
        vm.Display([card], Now.AddSeconds(1), false);
        Assert.DoesNotContain(nameof(DeviceRow.RuntimeEstimate), changes);
        vm.Display([card], Now.AddMinutes(36), false);
        Assert.Empty(row.RuntimeEstimate);
        Assert.DoesNotContain("预计", row.AccessibleName);
        Assert.Contains(nameof(DeviceRow.RuntimeEstimate), changes);

        vm.Display([card], Now, false);
        Assert.NotEmpty(row.RuntimeEstimate);
        vm.SetPaused(true);
        Assert.Empty(row.RuntimeEstimate);
        vm.SetPaused(false);
        Assert.NotEmpty(row.RuntimeEstimate);
        vm.SetHistory(null, false, 7);
        Assert.Empty(row.RuntimeEstimate);
        vm.SetHistory(book, true, 7);
        Assert.NotEmpty(row.RuntimeEstimate);
        var paused = book.CopyForEdit();
        paused.SetPaused(true, Now);
        vm.SetHistory(paused, true, 7);
        Assert.Empty(row.RuntimeEstimate);
        paused.SetPaused(false, Now);
        vm.SetHistory(paused, true, 7);
        Assert.Empty(row.RuntimeEstimate);
        vm.SetHistory(book, true, 7);
        Assert.NotEmpty(row.RuntimeEstimate);
        book.ClearDevice(card, new Preferences(), Now);
        vm.SetHistory(book, true, 7);
        Assert.Empty(row.RuntimeEstimate);
        Assert.Equal("60%", row.Value);
    }

    [Fact]
    public void HomeNeverBorrowsAnotherModesOrPartsEstimateAndRejectsUnconfirmedSamples()
    {
        var book = MeasuredRun();
        var card = Card(Now, 60);
        var active = card.Active;
        var live = Assert.Single(active.Current);
        var other = live with { Value = live.Value with { Part = "other" } };
        var row = new DeviceRow(card, Now, book);
        row.PropertyChanged += (_, _) => { };
        foreach (var channel in new[]
        {
            active with { Device = Mouse with { Key = new("wired", LinkKind.Cable) } },
            active with { Current = [other], Last = [other] },
            active with { Current = [] },
            active with { Paused = true },
            active with { BusReleased = true },
            active with { State = LinkState.Offline },
            active with { Error = Failure.Pending },
            active with { Current = [live with { EvidenceAt = Now.AddSeconds(1) }] },
            Card(Now, 60, ChargeState.Charging).Active,
            Card(Now, 60, ChargeState.Unknown).Active,
            Card(Now, 60, ChargeState.Full).Active,
            Card(Now, 60, source: Origin.Windows).Active,
            Card(Now, 59).Active
        })
        {
            Assert.NotEmpty(row.RuntimeEstimate);
            row.Update(card with { Active = channel, Channels = [channel] }, Now, book);
            Assert.Empty(row.RuntimeEstimate);
            Assert.DoesNotContain("预计", row.AccessibleName);
            row.Update(card, Now, book);
        }
    }

    [Fact]
    public void SparseLongRangeUsesActualDatesAndDoesNotStretchOrExtrapolateAShortRun()
    {
        var book = new BatteryHistory(null, Now);
        for (int i = 0; i <= 8; i++)
        {
            var at = Now.AddMinutes((i - 8) * 30);
            book.Observe([Card(at, 70 - i)], at);
        }
        var row = new DeviceRow(Card(Now, 62), Now);
        var shortRange = Trend.Create(book, row, Now);
        Assert.Empty(shortRange.FirstDate);
        Assert.Empty(shortRange.Coverage);
        Assert.NotNull(shortRange.Analysis.Remaining);
        foreach (int days in new[] { 7, 30 })
        {
            var trend = Trend.Create(book, row, Now, days);
            Assert.Equal(shortRange.Points, trend.Points);
            Assert.Equal(days * 86400, trend.End - trend.Start);
            Assert.Contains("4 小时", trend.Coverage);
            Assert.NotEqual(trend.FirstDate, trend.SecondDate);
            Assert.Equal(5, trend.FirstDate.Length);
            Assert.Null(trend.Analysis.Remaining);
            Assert.NotNull(trend.Analysis.PointsPerHour);
            Assert.DoesNotContain("预计", trend.Caption);
        }
    }

    [Fact]
    public void OlderBoundCableCannotStretchARecentWirelessEstimateIntoAWeek()
    {
        var book = new BatteryHistory(null, Now);
        var cable = Mouse with { Key = new("earlier", LinkKind.Cable) };
        var prefs = new Preferences { Groups = { [cable.Id] = Mouse.Id, [Mouse.Id] = Mouse.Id } };
        var older = Now.AddDays(-3);
        book.Observe(DeviceLayout.Cards([Card(older, 92).Active with { Device = cable }], prefs), older);
        for (int i = 0; i <= 8; i++)
        {
            var at = Now.AddMinutes((i - 8) * 30);
            book.Observe([Card(at, 70 - i)], at);
        }
        var current = Assert.Single(DeviceLayout.Cards([Card(Now, 62).Active], prefs));
        var week = Trend.ForDevice(book, current, Now, 7, null);
        Assert.Equal(10, week.Points.Count);
        Assert.Equal(EstimateStatus.SparseRange, week.Analysis.Status);
        Assert.Null(week.Analysis.Remaining);
        Assert.NotNull(Trend.ForDevice(book, current, Now, 1, null).Analysis.Remaining);
    }

    [Fact]
    public void OldWirelessCorroborationDoesNotExtendCoverageOfANewConnection()
    {
        var book = new BatteryHistory(null, Now);
        var peer = Mouse with { Key = new("earlier-wireless", LinkKind.NearLink) };
        var prefs = new Preferences { Groups = { [peer.Id] = Mouse.Id, [Mouse.Id] = Mouse.Id } };
        prefs.KnownConnections[peer.Id] = new(DeviceKind.Mouse, Vendor.Other, null);
        for (int i = 8; i >= 0; i--)
        {
            var at = Now.AddDays(-2).AddMinutes(-15 * i);
            var sample = Card(at, 75 + (i + 1) / 2 * 5).Active with { Device = peer };
            book.Observe(DeviceLayout.Cards([sample], prefs), at);
        }
        GaugeRun(book, Now, 50);
        var current = Assert.Single(DeviceLayout.Cards([Card(Now, 50).Active], prefs));
        var day = Trend.ForDevice(book, current, Now, 1, null);
        Assert.True(day.Analysis.CrossMode);
        Assert.NotNull(day.Analysis.Range);
        foreach (int days in new[] { 7, 30 })
        {
            var plot = Trend.ForDevice(book, current, Now, days, null);
            Assert.Equal(18, plot.Points.Count);
            Assert.Equal(EstimateStatus.SparseRange, plot.Analysis.Status);
            Assert.Null(plot.Analysis.Range);
            Assert.DoesNotContain("预计", plot.Caption);
        }
    }

    [Fact]
    public void ArchivedRoutesAreSelectedExplicitlyAndCannotSupplyLiveLevelsOrForecasts()
    {
        var wired = Mouse with { Key = new("other-transport", LinkKind.Cable) };
        var prefs = new Preferences { Groups = { [wired.Id] = Mouse.Id, [Mouse.Id] = Mouse.Id } };
        var vm = new PanelViewModel();
        var history = new BatteryHistory(null, Now);
        for (int i = 0; i < 9; i++)
        {
            var at = Now.AddDays(-2).AddMinutes(i * 20);
            var sample = Card(at, 17 - i).Active with { Device = wired };
            history.Observe(DeviceLayout.Cards([sample], prefs), at);
        }
        var current = Card(Now, 80);
        var cards = DeviceLayout.Cards([current.Active], prefs);
        history.Observe(cards, Now);
        vm.Display(cards, Now, false);
        vm.SetHistory(history, true, 7);
        vm.Open(Mouse.Id);
        Assert.Equal(3, vm.HistoryConnections.Count);
        Assert.Equal("全部连接", vm.HistoryConnections[0].Label);
        Assert.Equal(Trend.CombinedKey, vm.HistoryConnection);
        Assert.True(vm.CanChooseHistoryConnection);
        Assert.Equal("80%", vm.Chart!.CurrentLabel);
        vm.HistoryConnection = "unbound";
        Assert.Equal(Trend.CombinedKey, vm.HistoryConnection);
        vm.HistoryConnection = wired.Id;
        Assert.True(vm.Chart.Archived);
        Assert.Empty(vm.Chart.Points);
        Assert.Contains("没有记录", vm.Chart.Caption);
        Assert.Equal("有线 · 历史记录", vm.Chart.Heading);
        Assert.Equal("暂无记录", vm.Chart.MetricTitle);
        Assert.Equal("—", vm.Chart.MetricValue);
        vm.HistoryRangeIndex = 1;
        vm.Display(cards, Now.AddMinutes(1), false);
        Assert.Equal(wired.Id, vm.HistoryConnection);
        Assert.Contains("历史", vm.Chart.Caption);
        Assert.Equal(9, vm.Chart.Points.Count);
        Assert.Equal("末次记录", vm.Chart.MetricTitle);
        Assert.Equal("9%", vm.Chart.MetricValue);
        Assert.Contains("2 小时 40 分钟", vm.Chart.Coverage);
        Assert.Equal("当前 · 2.4G", vm.LiveCaption);
        Assert.Equal("—", vm.Chart.CurrentLabel);
        Assert.Null(vm.Chart.Analysis.Remaining);
        Assert.Null(vm.Chart.Analysis.PointsPerHour);
        Assert.False(vm.Chart.IsLow || vm.Chart.IsCritical);
        Assert.Equal(80, vm.Selected!.Percent);
        Assert.Equal("80%", vm.Lowest!.Value);
        var csv = PeriDock.Application.Storage.LocalExport.HistoryCsv(vm.Chart.Points, vm.Chart.Connection, vm.Chart.Position);
        Assert.Contains(",Cable,", csv);
        Assert.DoesNotContain(",80,", csv);
        vm.Display([current], Now.AddMinutes(2), false);
        Assert.False(vm.CanChooseHistoryConnection);
        Assert.False(vm.Chart.Archived);
        Assert.Equal(Mouse.Id, vm.HistoryConnection);
        vm.Display(cards, Now.AddMinutes(2), false);
        vm.HistoryConnection = wired.Id;
        var switched = DeviceLayout.Cards([Card(Now, 56).Active with { Device = wired }], prefs);
        vm.Display(switched, Now.AddMinutes(3), false);
        Assert.False(vm.Chart.Archived);
        Assert.Equal(wired.Id, vm.HistoryConnection);
        Assert.Equal("56%", vm.Chart.CurrentLabel);
        vm.HistoryConnection = Mouse.Id;
        Assert.True(vm.Chart.Archived);
        vm.SetPaused(true);
        Assert.Null(vm.Chart);
        Assert.Empty(vm.HistoryConnections);
        Assert.Empty(vm.LiveCaption);
        vm.SetPaused(false);
        Assert.True(vm.Chart!.Combined);
        vm.HistoryConnection = Mouse.Id;
        var offline = switched[0].Active with { State = LinkState.Offline, Current = [] };
        vm.Display(DeviceLayout.Cards([offline], prefs), Now.AddMinutes(4), false);
        Assert.True(vm.Chart!.Archived);
        Assert.Null(vm.Chart.CurrentPercent);
        Assert.Empty(vm.LiveCaption);
        vm.HistoryConnection = Trend.CombinedKey;
        Assert.True(vm.Chart.Combined);
        Assert.Null(vm.Chart.CurrentPercent);
        Assert.Null(vm.Chart.Analysis.Remaining);
        Assert.Equal(10, vm.Chart.Points.Count);
        Assert.False(vm.Selected!.ShowValue);
        Assert.Empty(vm.LiveCaption);
    }

    [Fact]
    public void ReturningToAnUnmeteredKeyboardModeRetainsOnlyTheTimelineAndNeverTheOldLevel()
    {
        var vm = new PanelViewModel();
        var history = new BatteryHistory(null, Now);
        var bluetooth = KeyboardModes.Node75Radio(Now, bluetooth: true);
        history.Observe([bluetooth], Now);
        vm.SetHistory(history, true, 7);
        vm.Display([bluetooth], Now, false);
        vm.Open(bluetooth.Id);
        Assert.Equal(Trend.CombinedKey, vm.HistoryConnection);
        Assert.Equal("72%", vm.Chart!.CurrentLabel);
        var receiver = KeyboardModes.Node75Radio(Now.AddMinutes(5));
        vm.Display([receiver], Now.AddMinutes(5), false);
        Assert.True(vm.ShowHistory);
        Assert.Empty(vm.Selected!.Value);
        Assert.Empty(vm.LiveCaption);
        Assert.Equal("—", vm.Chart.CurrentLabel);
        Assert.Equal(72, Assert.Single(vm.Chart.Points).Percent);
        Assert.Equal(LinkKind.BluetoothLE, vm.Chart.LinkAt(0));
        Assert.Null(vm.Chart.Analysis.Remaining);
        vm.HistoryConnection = receiver.Device.Id;
        Assert.Empty(vm.Chart.Points);
        Assert.Null(vm.Chart.CurrentPercent);
        vm.Display([KeyboardModes.WiredOnly()], Now.AddMinutes(6), false);
        Assert.True(vm.Chart.Combined);
        Assert.Equal("—", vm.Chart.CurrentLabel);
        Assert.Equal(72, Assert.Single(vm.Chart.Points).Percent);
        vm.HistoryConnection = KeyboardModes.Ble.Id;
        Assert.True(vm.Chart.Archived);
        Assert.Equal("72%", vm.Chart.MetricValue);
        Assert.Null(vm.Chart.CurrentPercent);
        Assert.Empty(vm.Selected.Value);
    }

    [Fact]
    public void BindingAndUnbindingChangesTheViewWithoutRewritingEitherChannel()
    {
        var cable = Mouse with { Key = new("view-cable", LinkKind.Cable) };
        var history = new BatteryHistory(null, Now);
        var vm = new PanelViewModel();
        var earlier = Now.AddHours(-1);
        var wired = Card(earlier, 78, ChargeState.Charging).Active with { Device = cable };
        var current = Card(Now, 76);
        history.Observe(DeviceLayout.Cards([wired], new()), earlier);
        history.Observe([current], Now);
        string original = System.Text.Json.JsonSerializer.Serialize(history.Snapshot());
        var bound = DeviceLayout.Cards([current.Active], new Preferences
            { Groups = { [Mouse.Id] = Mouse.Id, [cable.Id] = Mouse.Id } });
        vm.SetHistory(history, true, 7);
        vm.Display([current], Now, false);
        vm.Open(Mouse.Id);
        Assert.Equal(76, Assert.Single(vm.Chart!.Points).Percent);
        for (int i = 0; i < 2; i++)
        {
            vm.Display(bound, Now, false);
            Assert.True(vm.Chart.Combined);
            Assert.Equal([78, 76], vm.Chart.Points.Select(p => (int)p.Percent));
            vm.ParkHistory();
            Assert.Equal(Trend.CombinedKey, vm.HistoryConnection);
            vm.Display(bound, Now, false);
            Assert.True(vm.Chart!.Combined);
            vm.HistoryConnection = cable.Id;
            Assert.Equal(78, Assert.Single(vm.Chart.Points).Percent);
            vm.Display([current], Now, false);
            Assert.False(vm.Chart.Combined);
            Assert.Equal(76, Assert.Single(vm.Chart.Points).Percent);
            Assert.False(vm.CanChooseHistoryConnection);
            Assert.Equal(original, System.Text.Json.JsonSerializer.Serialize(history.Snapshot()));
        }
    }

    [Fact]
    public void ConnectionNumbersAgreeWithBindingsEvenWhenTheFirstModeHasNoRecordedSamples()
    {
        var history = new BatteryHistory(null, Now);
        var vm = new PanelViewModel();
        var first = new ChannelKey("A", LinkKind.BluetoothLE);
        var second = Mouse with { Key = new("B", LinkKind.BluetoothLE) };
        var third = Mouse with { Key = new("C", LinkKind.BluetoothLE) };
        var prefs = new Preferences { Groups = { [first.Id] = second.Id, [second.Id] = second.Id, [third.Id] = second.Id } };
        var sample = Card(Now, 48).Active;
        history.Observe(DeviceLayout.Cards([sample with { Device = third }], prefs), Now);
        var active = DeviceLayout.Cards([sample with { Device = second }], prefs);
        vm.Display(active, Now, false);
        vm.SetHistory(history, true, 7);
        vm.Open(second.Id);
        Assert.Equal(3, vm.BoundModes.Count);
        Assert.Equal(4, vm.HistoryConnections.Count);
        Assert.Equal("全部连接", vm.HistoryConnections[0].Label);
        Assert.Equal("蓝牙 2 · 当前连接", vm.HistoryConnections[1].Label);
        Assert.Equal("蓝牙 1 · 暂无记录", vm.HistoryConnections[2].Label);
        Assert.Equal("蓝牙 3 · 历史记录", vm.HistoryConnections[3].Label);
        Assert.Equal(third.Id, vm.HistoryConnections[3].Key);
        vm.HistoryConnection = first.Id;
        Assert.True(vm.Chart!.Archived);
        Assert.Empty(vm.Chart.Points);
        Assert.Null(vm.Chart.CurrentPercent);
        Assert.Contains("还没有", vm.Chart.Caption);
        vm.HistoryConnection = third.Id;
        Assert.Equal("当前 · 蓝牙 2", vm.LiveCaption);
        Assert.Equal("蓝牙 3 · 末次记录", vm.Chart!.Heading);
    }

    [Fact]
    public void ComparisonUsesTheSameTimeAxisAndNeverJoinsChannelsOrUsesTheirValuesForEstimates()
    {
        var book = new BatteryHistory(null, Now);
        var cable = Mouse with { Key = new("history-cable", LinkKind.Cable) };
        var prefs = new Preferences { Groups = { [cable.Id] = Mouse.Id, [Mouse.Id] = Mouse.Id } };
        for (int i = 0; i < 25; i++)
        {
            var at = Now.AddMinutes((i - 24) * 20);
            bool wired = i is >= 9 and < 18;
            var view = wired ? Card(at, 35 + (i - 9) * 4, ChargeState.Charging).Active with { Device = cable } :
                Card(at, i < 9 ? 44 - i : 68 - (i - 18)).Active;
            book.Observe(DeviceLayout.Cards([view], prefs), at);
        }
        var current = DeviceLayout.Cards([Card(Now, 62).Active], prefs);
        var vm = new PanelViewModel();
        vm.SetHistory(book, true, 7);
        vm.Display(current, Now, false);
        vm.Open(Mouse.Id);
        Assert.True(vm.Chart!.Combined);
        Assert.Equal(25, vm.Chart.Points.Count);
        Assert.Equal(2, Enumerable.Range(1, 24).Count(vm.Chart.SwitchAt));
        Assert.Equal("62%", vm.Chart.CurrentLabel);
        Assert.NotEmpty(vm.Chart.ChargeSummary);
        vm.ToggleTimeline();
        Assert.True(vm.ShowTimeline);
        var series = vm.Timeline.Select(x => x.Series).ToArray();
        Assert.Equal(2, series.Length);
        Assert.Equal(series[0].Start, series[1].Start);
        Assert.Equal(series[0].End, series[1].End);
        Assert.True(series[0].Points[9].BreakBefore);
        Assert.All(series, x => { Assert.Null(x.Analysis.Remaining); Assert.Null(x.CurrentPercent); });
        Assert.All(series[1].Points, x => Assert.Equal(Phase.Charging, x.Phase));
        Assert.Equal("当前 · 2.4G", vm.LiveCaption);
        var first = vm.Timeline[0];
        vm.HistoryRangeIndex = 1;
        Assert.Same(first, vm.Timeline[0]);
        Assert.All(vm.Timeline, x => Assert.Equal(7, x.Series.Days));
        vm.ParkHistory();
        Assert.Empty(vm.Timeline);
        vm.Display(current, Now, false);
        Assert.True(vm.ShowTimeline);
        vm.Display([Card(Now, 62)], Now, false);
        Assert.Empty(vm.Timeline);
        Assert.False(vm.ShowTimeline);
        vm.ToggleTimeline();
        Assert.False(vm.ShowTimeline);
    }

    [Fact]
    public void ArchivedHeadsetPartsStaySeparateForDuplicateTransportsAndDisappearOnClear()
    {
        var history = new BatteryHistory(null, Now);
        var vm = new PanelViewModel();
        var present = Mouse with { Kind = DeviceKind.Headset };
        var options = new Preferences();
        var routeIds = new List<string>();
        foreach (string instance in new[] { "one", "two" })
        {
            var pair = present with { Key = new(instance, LinkKind.BluetoothLE) };
            options.Groups[pair.Id] = present.Id;
            routeIds.Add(pair.Id);
            RecordedCell Read(string part, int value, BatteryPosition position) =>
                new(new(part, value, null, Origin.Gatt, Now, Now, Position: position), Now);
            RecordedCell[] parts = [Read("bas-0030", instance == "one" ? 49 : 94, BatteryPosition.Right),
                Read("bas-0010", 67, BatteryPosition.Left)];
            var channel = new ChannelView(pair, LinkState.Online, Failure.None, parts, parts, false);
            history.Observe(DeviceLayout.Cards([channel], options), Now);
        }
        var live = Card(Now, 28).Active with { Device = present };
        var cards = DeviceLayout.Cards([live], options);
        vm.SetHistory(history, true, 7);
        vm.Display(cards, Now, false);
        vm.Open(present.Id);
        Assert.Equal(4, vm.HistoryConnections.Select(c => c.Label).Distinct().Count());
        Assert.DoesNotContain("one", vm.HistoryConnections[1].ToString());
        vm.ToggleTimeline();
        Assert.Equal(5, vm.Timeline.Count);
        Assert.False(vm.Timeline[0].Series.HasSamples);
        Assert.Equal(5, vm.Timeline.Select(x => x.Title).Distinct().Count());
        Assert.Equal(2, vm.Timeline.Count(x => x.Series.Position == BatteryPosition.Right));
        vm.ToggleTimeline();
        vm.HistoryConnection = routeIds[1];
        Assert.Equal("左耳", vm.Chart!.PartLabel);
        vm.HistoryPart = "bas-0030";
        Assert.Equal("右耳", vm.Chart.PartLabel);
        Assert.Equal("94%", vm.Chart.MetricValue);
        vm.Alias = "未保存的别名";
        vm.ParkHistory();
        Assert.Null(vm.Chart);
        Assert.Equal(routeIds[1], vm.HistoryConnection);
        vm.Display(cards, Now.AddMinutes(2), false);
        Assert.Equal("未保存的别名", vm.Alias);
        Assert.Equal("右耳", vm.Chart!.PartLabel);
        Assert.Equal("94%", vm.Chart.MetricValue);
        vm.HistoryConnection = routeIds[0];
        Assert.Equal("左耳", vm.Chart.PartLabel);
        vm.HistoryPart = "bas-0030";
        Assert.Equal("49%", vm.Chart.MetricValue);
        Assert.Equal(4, history.ClearDevice(cards[0], options, Now));
        vm.SetHistory(history, true, 7);
        Assert.True(vm.CanChooseHistoryConnection);
        Assert.Empty(vm.Chart.Points);
        Assert.Equal("—", vm.Chart.CurrentLabel);
        vm.HistoryConnection = Trend.CombinedKey;
        Assert.Empty(vm.Chart.Points);
        Assert.Equal("28%", vm.Chart.CurrentLabel);
    }

    [Fact]
    public void SingleOfflineDevicesOnlyShowRecordedHistoryAndNeverTheOldLiveValue()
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
        Assert.True(vm.ShowHistory);
        Assert.True(vm.Chart!.Archived);
        Assert.Equal(38, Assert.Single(vm.Chart.Points).Percent);
        Assert.Null(vm.Chart.CurrentPercent);
        Assert.Null(vm.Chart.Analysis.Remaining);
        Assert.Empty(vm.Selected!.Value);
        Assert.Empty(vm.LiveCaption);
        Assert.False(vm.CanChooseHistoryConnection);
        vm.Display([card], Now, false);
        Assert.False(vm.Chart!.Archived);
        Assert.Equal("38%", vm.Chart.CurrentLabel);
        vm.Display([card with { Active = offline, Channels = [offline] }], Now, false);
        vm.SetHistory(new BatteryHistory(null, Now), true, 7);
        Assert.False(vm.ShowOverview);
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
        vm.HistoryRangeIndex = 1;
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
        vm.HistoryRangeIndex = 1;
        Assert.Equal(1, vm.Chart.Days);
    }

    [Fact]
    public void ExplicitSelectionSurvivesArrivalAndLossOfASiblingWithoutCopyingItsLevel()
    {
        var vm = new PanelViewModel();
        var history = new BatteryHistory(null, Now);
        var device = new Endpoint(new("pair", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset, LinkState.Online);
        RecordedCell Read(string key, int percent, BatteryPosition pos) =>
            new(new(key, percent, null, Origin.Gatt, Now, Now, Position: pos), Now);
        var right = Read("bas-0010", 70, BatteryPosition.Right);
        var box = Read("bas-0030", 23, BatteryPosition.Case);
        var left = Read("bas-0090", 6, BatteryPosition.Left);
        void Display(RecordedCell[] known, RecordedCell[] live)
        {
            var active = new ChannelView(device, LinkState.Online, Failure.None, known, live, false);
            var cards = DeviceLayout.Cards([active], new());
            history.Observe(cards, Now);
            vm.Display(cards, Now, false);
        }
        vm.SetHistory(history, true, 7);
        Display([right, box], [right, box]);
        vm.Open(device.Id);
        Assert.Equal(box.Value.Part, vm.HistoryPart);
        vm.HistoryPart = right.Value.Part;
        Display([right, left, box], [right, left, box]);
        Assert.Equal("右耳", vm.Chart!.PartLabel);
        Assert.Equal("70%", vm.Chart.CurrentLabel);
        vm.HistoryPart = "not-an-option";
        vm.HistoryRangeIndex = 1;
        Display([right, left, box], [left, box]);
        Assert.Equal(right.Value.Part, vm.Chart.Part);
        Assert.Equal(BatteryPosition.Right, vm.Chart.Position);
        Assert.Null(vm.Chart.CurrentPercent);
        Assert.Equal("—", vm.Chart.CurrentLabel);
        Assert.Equal(70, Assert.Single(vm.Chart.Points).Percent);
        var csv = PeriDock.Application.Storage.LocalExport.HistoryCsv(vm.Chart.Points, vm.Chart.Connection, vm.Chart.Position);
        Assert.Contains(",70,", csv);
        Assert.Contains(",Right,", csv);
        Assert.DoesNotContain(",Left,", csv);
        Display([left, box], [left, box]);
        Assert.Equal(left.Value.Part, vm.HistoryPart);
        Assert.Equal("6%", vm.Chart.CurrentLabel);
        vm.HistoryPart = right.Value.Part;
        Assert.Equal("—", vm.Chart.CurrentLabel);
        Assert.Equal(70, Assert.Single(vm.Chart.Points).Percent);
        Display([left, box], [left, box]);
        Assert.Equal(right.Value.Part, vm.HistoryPart);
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
        Trend Create(DeviceCard card) => Trend.Create(history, new DeviceRow(card, Now), Now);
        Assert.Contains("18 小时", Create(Card(Now, 72)).Caption);
        Assert.Contains("充电", Create(Card(Now, 72, ChargeState.Charging)).Caption);
        var cached = Create(Card(Now, 72, source: Origin.Windows));
        Assert.True(cached.HasSamples);
        Assert.Null(cached.CurrentPercent);
        Assert.DoesNotContain("预计", cached.Caption);
        history.Observe([], Now);
        var reconnected = Card(Now.AddMinutes(15), 70);
        history.Observe([reconnected], Now.AddMinutes(15));
        var next = Trend.Create(history, new(reconnected, Now.AddMinutes(15)), Now.AddMinutes(15));
        Assert.True(next.Points[^1].BreakBefore);
        Assert.DoesNotContain("预计", next.Caption);
    }
}
