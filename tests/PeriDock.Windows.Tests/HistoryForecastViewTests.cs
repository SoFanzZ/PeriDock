using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class HistoryViewTests
{
    private static void GaugeRun(BatteryHistory history, DateTimeOffset end, int final, int days = 7)
    {
        for (int i = 8; i >= 0; i--)
        {
            var at = end.AddMinutes(-15 * i);
            history.Observe([Card(at, final + (i + 1) / 2 * 5)], at, days);
        }
    }

    [Fact]
    public void CoarseProjectionUsesOnlyEligibleHistoryOfTheDisplayedChannelAndPart()
    {
        var history = new BatteryHistory(null, Now);
        GaugeRun(history, Now.AddDays(-2), 75);
        var before = history.Snapshot();
        GaugeRun(history, Now, 50);
        var card = Card(Now, 50);
        var row = new DeviceRow(card, Now, history);
        Assert.Equal("预计可用 4.5–5.5 小时", row.RuntimeEstimate);
        Assert.Contains(row.RuntimeEstimate, row.AccessibleName);
        foreach (int days in new[] { 1, 7, 30 })
        {
            var plot = Trend.Create(history, row, Now, days);
            Assert.Equal(days == 1 ? 9 : 18, plot.Points.Count);
            Assert.Equal(EstimateStatus.DischargeRange, plot.Analysis.Status);
            Assert.Contains(row.RuntimeEstimate, plot.Caption);
            Assert.Contains("2 段放电记录", plot.Caption);
            Assert.Empty(plot.RateLabel);
        }
        var live = Assert.Single(card.Active.Current);
        var other = live with { Value = live.Value with { Part = "other" } };
        foreach (var channel in new[]
        {
            card.Active with { Device = Mouse with { Key = new("wired", LinkKind.Cable) } },
            card.Active with { Current = [other], Last = [other] },
            card.Active with { State = LinkState.Offline },
            Card(Now, 50, source: Origin.Gatt).Active
        })
        {
            row.Update(card with { Active = channel, Channels = [channel] }, Now, history);
            Assert.Empty(row.RuntimeEstimate);
            Assert.Null(Trend.Create(history, row, Now).Analysis.Range);
        }

        var shortBook = new BatteryHistory(before, Now, 1);
        GaugeRun(shortBook, Now, 50, 1);
        row.Update(card, Now, shortBook);
        Assert.Empty(row.RuntimeEstimate);
        var paused = new BatteryHistory(before, Now);
        paused.SetPaused(true, Now.AddDays(-1));
        paused.SetPaused(false, Now.AddHours(-3));
        GaugeRun(paused, Now, 50);
        row.Update(card, Now, paused);
        Assert.Empty(row.RuntimeEstimate);
        Assert.Equal(EstimateStatus.Coarse, Trend.Create(paused, row, Now).Analysis.Status);
        history.ClearDevice(card, new Preferences(), Now);
        row.Update(card, Now, history);
        Assert.Empty(row.RuntimeEstimate);
    }

    [Fact]
    public void SlowGaugeLabelsDescribeMeasuredIntervalsAndCountRealRuns()
    {
        var history = new BatteryHistory(null, Now);
        foreach (var end in new[] { Now.AddDays(-4), Now.AddDays(-2), Now })
            for (int i = 9; i >= 0; i--)
            {
                var at = end.AddMinutes(-15 * i);
                history.Observe([Card(at, i == 9 ? 95 : i == 0 ? 85 : 90)], at);
            }
        var row = new DeviceRow(Card(Now, 85), Now, history);
        Assert.Equal("预计可用 32–36 小时", row.RuntimeEstimate);
        var chart = Trend.Create(history, row, Now);
        Assert.Contains("3 段放电记录的下降间隔", chart.Caption);
        Assert.Empty(chart.RateLabel);
        Assert.Equal("连续放电记录 2 小时 15 分钟", chart.SpanLabel);
    }

    [Fact]
    public void ChargingTimeTracksTheLiveSampleAndExpiresEvenOnAnUnchangedCard()
    {
        var history = new BatteryHistory(null, Now);
        for (int i = 4; i >= 0; i--)
        {
            var at = Now.AddMinutes(-15 * i);
            history.Observe([Card(at, 80 - i * 5, ChargeState.Charging)], at);
        }
        var card = Card(Now, 80, ChargeState.Charging);
        var vm = new PanelViewModel();
        vm.Display([card], Now, false);
        vm.SetHistory(history, true, 7);
        var row = Assert.Single(vm.Rows);
        var plot = Trend.Create(history, row, Now);
        Assert.Equal("预计 60–75 分钟充满", row.RuntimeEstimate);
        Assert.Contains(row.RuntimeEstimate, plot.Caption);
        Assert.Contains(row.RuntimeEstimate, row.AccessibleName);
        Assert.DoesNotContain("可用", row.RuntimeEstimate);
        Assert.Equal(EstimateStatus.UntilFull, plot.Analysis.Status);
        Assert.Equal(Now, plot.Analysis.LastCharging);
        Assert.Empty(plot.SpanLabel);
        vm.Display([card], Now.AddMinutes(16), false);
        Assert.Empty(row.RuntimeEstimate);
        Assert.DoesNotContain("预计", row.AccessibleName);
        Assert.DoesNotContain("预计", Trend.Create(history, row, Now.AddMinutes(16)).Caption);
        Assert.Equal("80%", row.Value);
    }
}
