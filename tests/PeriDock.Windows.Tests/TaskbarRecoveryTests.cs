using System.Windows;
using System.Windows.Controls;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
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

    private static void CheckWaitingTile()
    {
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
