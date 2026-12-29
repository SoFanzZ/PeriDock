using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class ReceiverStatusTests
{
    [Theory]
    [InlineData(Failure.Busy, ReadStage.SoftwareConflict, "已暂缓查询", "其他电量工具")]
    [InlineData(Failure.Unsupported, ReadStage.DeviceRejected, "没有有效电量", "明确拒绝")]
    [InlineData(Failure.Timeout, ReadStage.Receive, "回复超时", "未及时收到")]
    [InlineData(Failure.Timeout, ReadStage.Echo, "仅收到回显", "查询回显")]
    [InlineData(Failure.Timeout, ReadStage.Send, "发送超时", "发送请求超时")]
    [InlineData(Failure.AccessDenied, ReadStage.Send, "发送请求被拒绝", "Windows")]
    [InlineData(Failure.AccessDenied, ReadStage.Open, "打开接口被拒绝", "Windows")]
    [InlineData(Failure.AccessDenied, ReadStage.Receive, "读取回复被拒绝", "Windows")]
    [InlineData(Failure.InvalidReport, ReadStage.Decode, "读数异常", "未通过校验")]
    [InlineData(Failure.Pending, ReadStage.Unknown, "查询冷却中", "稍后")]
    public void DeviceAdviceDistinguishesTransportStageAndCooldown(Failure reason, ReadStage stage, string result, string text)
    {
        var device = new Endpoint(new("rx", LinkKind.Receiver), "无线鼠标", DeviceKind.Mouse, LinkState.Unknown,
            PreviewProtocol: true) { AutomaticTrigger = AutomaticReadTrigger.Activity };
        var view = new ChannelView(device, LinkState.Unknown, reason, [], [], false, true)
            { ReadingMode = ReadingMode.Automatic, ActivityCooling = true, ReadStage = stage };
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([view], new())), DateTimeOffset.UnixEpoch);
        Assert.Equal(result, row.Check.Result);
        Assert.Contains(text, row.Explanation);
        Assert.Equal(row.Check.Next, row.Explanation);
        Assert.DoesNotContain("%", row.Check.ToString());
        if (reason is Failure.Pending or Failure.Timeout or Failure.Busy or Failure.AccessDenied)
            Assert.Contains("冷却", row.Explanation);
    }

    [Fact]
    public void RadioPresenceCannotKeepAnExpiredChildOnline()
    {
        var device = new Endpoint(new("rx", LinkKind.Receiver), "无线鼠标", DeviceKind.Mouse, LinkState.Online);
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        var previous = now.AddMinutes(-15);
        var sample = new RecordedCell(new(Cell.Main, 75, null, Origin.StandardHid, previous, previous), previous);
        var view = new ChannelView(device, LinkState.Online, Failure.None, [sample], [], false);
        var card = Assert.Single(DeviceLayout.Cards([view], new()));
        var row = new DeviceRow(card, now);
        Assert.False(card.Online);
        Assert.Equal("读数已过期", row.Status);
        Assert.Equal("状态待确认", Assert.Single(row.ConnectionChecks).State);
        Assert.DoesNotContain("已连接", row.Check.Link);
        Assert.Contains("已过期", TrayTooltip.Resolve([card], false));
        Assert.DoesNotContain("75%", row.AccessibleName);
        var cable = view with { Device = device with { Key = new("cable", LinkKind.Cable) } };
        Assert.True(Assert.Single(DeviceLayout.Cards([cable], new())).Online);
    }

    [Theory]
    [InlineData(LinkKind.Cable, false)]
    [InlineData(LinkKind.Receiver, true)]
    public void DriverCoreBusyHintNamesCompetingSoftware(LinkKind link, bool shouldMove)
    {
        var device = new Endpoint(new("usb", link), "TYPE33ES", DeviceKind.Mouse, LinkState.Unknown)
            { BatteryProtocol = "DriverCore" };
        var view = new ChannelView(device, LinkState.Unknown, Failure.Busy, [], [], false) { Discovered = true };
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([view], new())), DateTimeOffset.UtcNow);
        Assert.Contains("BatteryHub Taskbar", row.Explanation);
        Assert.Equal(shouldMove, row.Explanation.Contains("移动鼠标"));
        Assert.Equal(row.Explanation, DeviceCheck.For(row).Next);
    }

    [Theory]
    [InlineData(true, true, "接收器已连接", "可能已休眠")]
    [InlineData(false, false, "未检测到接收器", "检查 USB")]
    [InlineData(true, false, "等待连接", "唤醒")]
    public void DiagnosticOnlySuggestsSleepWhenTheRadioSaysOffline(bool present, bool reported,
        string access, string hint)
    {
        var device = new Endpoint(new("radio", LinkKind.Receiver), "测试接收器", DeviceKind.Mouse, LinkState.Unknown);
        var view = new ChannelView(device, LinkState.Offline, Failure.Disconnected, [], [], false)
            { Discovered = present, ReceiverReportsOffline = reported };
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([view], new())), DateTimeOffset.UtcNow);
        var check = DeviceCheck.For(row);
        Assert.Equal(access, check.Access);
        Assert.Contains(hint, check.Next);
        Assert.Contains(hint, row.Explanation);
        Assert.Equal("未连接", row.Status);
        Assert.Empty(row.Value);
        if (!reported) Assert.DoesNotContain("休眠", row.Explanation);
    }

    [Theory]
    [InlineData(60000u, 0u, true)]
    [InlineData(60000u, 1u, false)]
    [InlineData(5u, 4294907296u, true)]
    [InlineData(10u, 4294967290u, false)]
    [InlineData(100u, 105u, false)]
    public void SessionIdleHintHandlesTickRolloverAndFutureTicks(uint now, uint last, bool idle) =>
        Assert.Equal(idle, WindowsIntegration.IsIdle(now, last));
}
