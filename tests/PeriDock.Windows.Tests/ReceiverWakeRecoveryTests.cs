using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Tests;

public sealed partial class CatalogContractTests
{
    [Fact]
    public async Task ReceiverWakeRecoveryNeedsNewSourceInputAndExpiryDoesNotClaimOnline()
    {
        // Exercise the production scheduling and UI with a descriptor and a
        // synthetic response. No real receiver, input stream or user settings.
        var device = HidInventory.Assemble(Type33(0x0084));
        var replay = new Replay();
        var clock = new CatalogClock();
        await using var monitor = new DeviceMonitor(new SingleEndpoint(device),
            [new HidBatteryAdapter(replay, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var hint = Assert.Single(monitor.ReceiverActivityTargets());
        List<SnapshotReason> changes = [];
        monitor.SnapshotRequested += changes.Add;
        monitor.SetReceiverListenerFailures(true, false);
        monitor.SetReceiverListenerFailures(true, false);
        Assert.Equal([SnapshotReason.Presentation], changes);
        Assert.False(monitor.RequestReceiverWake(hint));
        var before = monitor.Snapshot();
        var result = await monitor.RefreshAsync(true);
        Assert.Empty(replay.Queries);
        var current = monitor.Snapshot();
        var card = Assert.Single(current);
        Assert.Equal(ActivityIssue.ListenerUnavailable, card.Active.ActivityProblem);
        var row = new DeviceRow(card, clock.GetUtcNow());
        Assert.True(row.CanRetry);
        Assert.Equal("监听不可用", row.Status);
        Assert.Contains("监听不可用", TrayTooltip.Resolve(current, false));
        Assert.Contains("重试", row.Explanation);
        Assert.Contains("F5", row.Check.Next);
        Assert.Contains("自动重试", RefreshFeedback.Describe(before, current, card.Id, result));
        monitor.SetReceiverListenerFailures(false, true);
        Assert.Equal(ActivityIssue.None, Assert.Single(monitor.Snapshot()).Active.ActivityProblem);
        var restored = Assert.Single(monitor.ReceiverActivityTargets());
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Empty(replay.Queries);
        Assert.True(monitor.RequestReceiverWake(restored));
        clock.Advance(TimeSpan.FromSeconds(1));
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(73, Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance(TimeSpan.FromMinutes(11));
        var expired = Assert.Single(monitor.Snapshot());
        Assert.Null(expired.Percent);
        Assert.False(expired.Online);
        row = new DeviceRow(expired, clock.GetUtcNow());
        Assert.Equal("等待活动", row.Status);
        Assert.Contains("等待活动", TrayTooltip.Resolve([expired], false));
        Assert.Equal("等待活动", Assert.Single(row.ConnectionChecks).State);
        Assert.Contains("移动鼠标", row.CardDetail);
        Assert.DoesNotContain("已连接", row.Check.Link);
        Assert.Contains("已过期", row.Explanation);
        Assert.False(row.CanRetry);
        await monitor.RefreshAsync(true);
        Assert.Single(replay.Queries);
        Assert.Single(monitor.ReceiverActivityTargets());
    }
}
