using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public void MirrorSummaryTracksPartialDisplayRecoveryAndUnplug()
    {
        const string second = @"\\.\DISPLAY2", third = @"\\.\DISPLAY3";
        var visible = new TaskbarDisplayStatus("显示 3 台。");
        Assert.Equal(visible.Detail, TaskbarDisplayStatus.Summary(visible, []));
        Assert.Equal("已在 1/2 个屏幕显示。副屏空间不足。",
            TaskbarDisplayStatus.Summary(visible, [(second, TaskbarDisplayStatus.NoSpace)]));
        string delayed = TaskbarDisplayStatus.Summary(TaskbarDisplayStatus.SlowExplorer,
            [(second, visible), (third, TaskbarDisplayStatus.Unavailable)]);
        Assert.Contains("1/3", delayed);
        Assert.Contains("主屏任务栏响应慢", delayed);
        Assert.Contains("屏幕 3 任务栏不可用", delayed);
        Assert.Contains("0/2", TaskbarDisplayStatus.Summary(TaskbarDisplayStatus.Locating,
            [(second, TaskbarDisplayStatus.NoSpace)]));
        Assert.Equal("已在 2/2 个屏幕显示。显示 3 台。", TaskbarDisplayStatus.Summary(visible, [(second, visible)]));
        Assert.Contains("各屏按可用空间显示", TaskbarDisplayStatus.Summary(visible, [(second, new("显示 1 台。"))]));
        Assert.Equal(visible.Detail, TaskbarDisplayStatus.Summary(visible, []));
    }

    [Theory]
    [InlineData(96, 1080, 6)]
    [InlineData(144, 540, 2)]
    [InlineData(192, 640, 1)]
    public void SingleTilePagingFitsAboveTheTaskbarWithTrend(int dpi, int height, int expectedRows)
    {
        int barHeight = 40 * dpi / 96;
        var bar = new TaskbarFrame(1, new(-1024, height - barHeight, 1024, barHeight), null, (uint)dpi, 2,
            Screen: new(-1024, 0, 1024, height));
        const int primary = 120 + 92 + 26;
        var layout = TaskbarDetail.InlineLayout(bar, primary, 14);
        Assert.Equal(expectedRows, layout.Rows);
        Assert.True(Math.Ceiling(layout.Height * dpi / 96d) <= height - barHeight);
        Assert.Equal((1, primary), TaskbarDetail.InlineLayout(bar, primary, 1));
        Assert.Equal((14 + expectedRows - 1) / expectedRows, TaskbarDetail.Pages(14, layout.Rows));
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void NarrowStripOnlyGivesUpNumbersWhenItAddsVisibleTiles(int dpi)
    {
        foreach (var style in new[] { TaskbarStyle.Ring, TaskbarStyle.Bar })
        {
            var options = new TaskbarPreferences(Style: style);
            var gap = new PeriDock.Windows.Shell.PixelRect(-200, 12, 84 * dpi / 96, 40 * dpi / 96);
            var result = TaskbarLayout.FitAdaptive(gap, (uint)dpi, 2, options)!.Value;
            Assert.Equal(2, result.VisibleCount);
            Assert.False(result.ShowPercentage);
            Assert.False(TaskbarLayout.HasRoomForWaiting(gap, (uint)dpi, 2, 1, options));
            Assert.True(TaskbarLayout.HasRoomForWaiting(gap, (uint)dpi, 2, 1, options with { ShowPercentage = false }));
            Assert.False(TaskbarLayout.HasRoomForWaiting(gap, (uint)dpi, 3, 2, options));
            Assert.True(result.Bounds.Width <= gap.Width);
            Assert.True(TaskbarLayout.FitAdaptive(gap, (uint)dpi, 1, options)!.Value.ShowPercentage);
            Assert.True(TaskbarLayout.FitAdaptive(gap, (uint)dpi, 2, options with { KeepNumbers = true })!.Value.ShowPercentage);
            Assert.True(TaskbarLayout.FitAdaptive(gap, (uint)dpi, 2, options with { Density = TaskbarDensity.Regular })!.Value.ShowPercentage);
            Assert.True(TaskbarLayout.FitAdaptive(gap with { Width = 160 * dpi / 96 }, (uint)dpi, 2, options)!.Value.ShowPercentage);
            Assert.Null(TaskbarLayout.FitAdaptive(gap with { Width = 39 * dpi / 96 }, (uint)dpi, 2, options));
        }
    }

    [Fact]
    public void OnlySecondaryScreensGetAnExtraStripAndCancelPreservesAppearance()
    {
        Assert.Equal([@"\\.\DISPLAY2"], TaskbarGroup.SecondaryDisplays(
            [(@"\\.\DISPLAY1", true), (@"\\.\DISPLAY2", false), (@"\\.\display2", false), ("invalid", false)]));
        var editor = new TaskbarEditor();
        editor.Load(new());
        TaskbarPreferences? committed = null;
        editor.Committed += value => committed = value;
        editor.Begin.Execute(null);
        editor.DisplayIndex = editor.Displays.Count - 1;
        editor.Position = 400;
        editor.AutoShrink = false;
        editor.KeepPosition = false;
        Assert.True(editor.Draft.MirrorDisplays);
        Assert.False(committed!.MirrorDisplays);
        Assert.Equal(1000, committed.Position);
        editor.Cancel.Execute(null);
        Assert.Equal(committed, editor.Draft);
        Assert.True(committed.KeepNumbers && committed.HideDisconnectedImmediately);
    }

    [Theory]
    [InlineData(Failure.Unsupported, false, false, false, null)]
    [InlineData(Failure.Busy, true, true, true, "关闭厂商工具")]
    [InlineData(Failure.PreviewDisabled, true, false, false, "详情启用")]
    [InlineData(Failure.Pending, true, true, false, "唤醒后自动更新")]
    public void DiagnosticCardOnlyOffersActionableRetry(Failure failure, bool preview, bool enabled,
        bool retry, string? hint)
    {
        var e = new Endpoint(new("rx", LinkKind.Receiver), "测试", DeviceKind.Mouse, LinkState.Unknown,
            PreviewProtocol: preview) { ListenOnly = failure == Failure.Pending };
        var c = new ChannelView(e, LinkState.Unknown, failure, [], [], false, enabled);
        var row = new DeviceRow(new(e.Id, e.Name, new(), c, [c], false), DateTimeOffset.UnixEpoch);
        Assert.Equal(retry, row.CanRetry);
        if (hint != null)
        {
            Assert.Contains(hint, row.CardDetail);
            Assert.Contains(row.Check.Next, row.CardHelp);
        }
    }

    private static void CheckInlinePages()
    {
        var palette = ThemePalette.For(ColorTheme.Chestnut);
        var items = Enumerable.Range(0, 9).Select(i => new TaskbarDevice($"m{i}", $"Mouse {i}",
            DeviceKind.Mouse, i == 8 ? 8 : 70 + i, ChargeState.Discharging, i == 8, i == 8,
            LinkKind.Receiver)).ToArray();
        var layout = TaskbarLayout.FitAdaptive(new(0, 0, 68, 40), 96, items.Length, new())!.Value;
        Assert.True(layout.InlineOverflow);
        var detail = new TaskbarDetail();
        detail.Display(items[0], palette, false);
        var seen = new List<string>();
        for (int page = 0; page < TaskbarDetail.Pages(items.Length - 1, TaskbarDetail.PageSize); page++)
        {
            detail.DisplayInlinePage(items, layout.VisibleCount, page, TaskbarDetail.PageSize, palette);
            detail.Measure(new Size(284, 320));
            detail.Arrange(new Rect(0, 0, 284, 320));
            detail.UpdateLayout();
            Assert.Equal("70%", detail.Percentage.Text);
            Assert.Equal(Visibility.Visible, detail.InlineItems.Visibility);
            Assert.Contains($"{page + 1} / 2", Assert.IsType<TextBlock>(detail.InlineItems.Children[0]).Text);
            seen.AddRange(Descendants<TextBlock>(detail.InlineItems)
                .Where(t => t.Text.StartsWith("Mouse ", StringComparison.Ordinal)).Select(t => t.Text));
            Assert.True(detail.InlineItems.ActualHeight <= 200);
        }
        Assert.Equal(TaskbarDevices.Overflow(items, 1).Select(d => d.Title), seen);
        Assert.Equal("Mouse 8", seen[0]);

        detail.Display(items[0], palette, true);
        detail.DisplayInlinePage(items, 1, 1, 1, palette);
        Assert.Contains("2/8", detail.OtherTitle.Text);
        Assert.Contains("Mouse 1", detail.OtherTitle.Text);
        Assert.Equal("71%", detail.OtherValue.Text);
        Assert.Equal(Visibility.Collapsed, detail.InlineItems.Visibility);
        detail.ReleaseContent();
        Assert.Empty(detail.OtherValue.Text);
        Assert.Empty(detail.InlineItems.Children);
    }

    private static void CheckWaitingTile()
    {
        CheckInlinePages();
        var palette = ThemePalette.For(ColorTheme.Chestnut);
        var idle = new TaskbarDevice("test", "无线鼠标", DeviceKind.Mouse, null, ChargeState.Unknown,
            false, false, LinkKind.Receiver) { WaitingForLink = true };
        var strip = new TaskbarStrip();
        var detail = new TaskbarDetail();
        foreach (var style in new[] { TaskbarStyle.Ring, TaskbarStyle.Bar })
        foreach (bool digits in new[] { true, false })
        {
            var layout = TaskbarLayout.FitAdaptive(new(0, 0, 95, 40), 96, 1, new(Style: style, ShowPercentage: digits))!.Value;
            var live = idle with { WaitingForLink = false, Percent = 55, Charge = ChargeState.Charging };
            foreach (var d in new[] { live, idle })
            {
                strip.Display([d], layout, palette);
                detail.Display(d, palette, false);
                strip.Measure(new Size(layout.Bounds.Width, 32));
                strip.Arrange(new Rect(0, 0, layout.Bounds.Width, 32));
                strip.UpdateLayout();
            }
            Assert.Equal("等待", detail.Percentage.Text);
            Assert.Contains("等待设备回应", detail.Connection.Text);
            Assert.Equal(Visibility.Collapsed, detail.PercentGauge.Visibility);
            detail.Display(idle with { ActivityProblem = ActivityIssue.ListenerUnavailable }, palette, false);
            Assert.Contains("监听暂不可用", detail.Connection.Text);
            Assert.Equal("稍后自动重试", detail.RawLabel.Text);
            detail.Display(idle with { ActivityProblem = ActivityIssue.SourceUnclear }, palette, false);
            Assert.Equal("请核对接收器", detail.RawLabel.Text);
            var text = Descendants<TextBlock>(strip).Where(t => t.ActualWidth > 0).Select(t => t.Text).ToList();
            Assert.Contains("–", text);
            Assert.DoesNotContain(text, t => t.Contains('%') || t == "V");
            Assert.DoesNotContain(Descendants<Border>(strip), b => b.Name == "MeterFill" && b.ActualWidth > 0);
            Render(strip, $"waiting-{style}-{digits}", layout.Bounds.Width, 32, 3);
        }
    }
}
