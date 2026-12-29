using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

internal static class RefreshFeedback
{
    internal static string AfterRestore(IReadOnlyList<DeviceCard> cards, string bus)
    {
        var attached = cards.SelectMany(c => c.Channels)
            .Where(c => c.Discovered && c.Device.BusId == bus).ToArray();
        if (attached.Length == 0) return "接口未连接，请重新连接设备。";
        if (attached.Any(c => c.BusReleased)) return "接口已再次让出。";
        var active = attached.Where(c => !c.Paused).ToArray();
        if (active.Length == 0) return "已收回接口。单独暂停的设备保持暂停。";
        if (active.Any(c => c.Error == Failure.Busy)) return "接口仍被占用，请先关闭网页驱动。";
        if (active.Length == 1 && DeviceRow.ChannelStatus(active[0]) is { } state)
            return $"已收回接口。{state}。";
        return active.Length > 1 ? $"已收回接口，{active.Length} 条连接已恢复监控。" : "已收回接口，监控已恢复。";
    }

    internal static string Describe(IReadOnlyList<DeviceCard> before, IReadOnlyList<DeviceCard> after,
        string? target, RefreshResult result)
    {
        var cards = after.Where(c => target == null ? c.PanelGroup != PanelGroup.Hidden : c.Id == target).ToArray();
        if (cards.Length == 0) return target == null ? "已检查连接，暂无可刷新的设备。" : "设备连接已变化，请重新查看。";
        int updated = 0, limited = 0;
        DeviceCard? waiting = null;
        bool listening = false, running = false, released = false;
        foreach (var card in cards)
        {
            var channel = card.Active;
            if (channel.BusReleased) { released = true; continue; }
            if (card.Paused) continue;
            if (card.Online && channel.Error == Failure.None && channel.Current.Count > 0 &&
                HasNewEvidence(channel, before.FirstOrDefault(c => c.Id == card.Id)))
            {
                updated++;
                continue;
            }
            if (result.CoolingDown?.Contains(card.Device.Id) == true)
            {
                limited++;
                waiting = card;
            }
            running |= result.InProgress?.Contains(card.Device.Id) == true;
            listening |= card.Device.ListenOnly && channel.PreviewEnabled &&
                channel.Error is Failure.None or Failure.Pending or Failure.Timeout;
        }
        if (updated > 0)
        {
            var summary = cards.Length == 1 ? "电量已更新。" : $"{updated} 台设备的电量已更新。";
            return summary + (limited > 0 ? ProtectionHint(waiting!, limited, result) : listening ? "部分设备仍在等待上报。" : "");
        }
        if (released) return "接口已让出，请关闭网页驱动后恢复监控。";
        if (cards is [{ Active.ActivityProblem: ActivityIssue.ListenerUnavailable }]) return "活动监听暂不可用，将自动重试。";
        if (cards is [{ Active.ActivityProblem: ActivityIssue.SourceUnclear }]) return "活动来源待确认，请核对接收器。";
        if (waiting != null) return ProtectionHint(waiting, limited, result);
        if (running) return "正在读取电量，请稍候。";
        if (listening) return "正在等待设备上报，唤醒或使用设备即可。";
        if (cards.Length == 1 && DeviceRow.ChannelStatus(cards[0].Active) is { } status)
            return status + "。";
        return "已检查连接，暂无新读数。";
    }

    private static string ProtectionHint(DeviceCard card, int count, RefreshResult result)
    {
        if (count > 1) return $"{count} 台设备刚检查过，请稍后再试。";
        if (result.SecondsLeft(card.Device.Id) is not int seconds) return "刚检查过，请稍后再试。";
        // Avoid cutting a custom alias in the middle of an emoji.
        var label = card.Title.Length is > 0 and <= 16 ? card.Title : DeviceRow.KindName(card.Device.Kind);
        return $"{label} 刚检查过，约 {seconds} 秒后可重试。";
    }

    private static bool HasNewEvidence(ChannelView channel, DeviceCard? before)
    {
        var prior = before?.Channels.FirstOrDefault(c => c.Device.Id == channel.Device.Id);
        foreach (var cell in channel.Current)
        {
            if (cell.EvidenceAt is not { } when || !cell.Value.IsValid) continue;
            var previous = prior?.Last.FirstOrDefault(c => c.Value.Part == cell.Value.Part);
            if (previous?.EvidenceAt is not { } last || when > last) return true;
        }
        return false;
    }
}
