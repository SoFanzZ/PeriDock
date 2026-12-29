using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Windows.Tests;

public sealed class ReceiverStatusTests
{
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
