using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop.Shell;

internal static class TrayTooltip
{
    internal static string Resolve(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        if (paused) return "PeriDock · 监控已暂停";
        var card = DeviceLayout.TrayCard(cards) ??
            cards.FirstOrDefault(c => c.PanelGroup == PanelGroup.Connected) ??
            cards.FirstOrDefault(c => c.PanelGroup != PanelGroup.Hidden &&
                (c.Paused || c.Active.ExpiredReceiver || c.Active.ActivityProblem != ActivityIssue.None ||
                c.Active is { Discovered: true, State: not LinkState.Offline,
                    Error: Failure.Busy or Failure.PreviewDisabled or Failure.Pending or Failure.Timeout or Failure.AccessDenied }));
        if (card == null) return "PeriDock · 等待设备连接";
        if (card.Options.Paused) return Tip(card.Title, "已暂停");
        if (DeviceRow.ChannelStatus(card.Active) is { } status) return Tip(card.Title, status);

        // The charge status must belong to the same fresh cell as the percentage.
        if (card.ConfirmedBattery is not { Percent: int percent } minimum)
        {
            var sample = card.Active.DisplayReading;
            return Tip(card.Title, sample == null ? "已连接 · 暂无有效电量" :
                sample.Value.ChargeOnly ? "充电中 · 暂无电量读数" :
                (sample.Value.Tier != null ? "电量档位 " : "电压 ") + DeviceRow.FormatValue(sample.Value) +
                (sample.Value.Charge switch
                {
                    ChargeState.Charging => " · 充电中",
                    ChargeState.Full => " · 已充满",
                    _ => sample.Value.Tier == BatteryTier.Low ? " · 电量偏低" :
                        sample.Value.Tier == BatteryTier.Empty ? " · 电量耗尽" : ""
                }));
        }

        var charge = minimum.Charge switch
        {
            ChargeState.Charging => " · 充电中",
            ChargeState.Full => " · 已充满",
            _ => ""
        };
        var level = charge.Length > 0 ? "" : percent <= card.Options.Critical ? " · 电量紧急" :
            percent <= card.Options.Low ? " · 电量偏低" : " · 电量正常";
        var parts = HeadsetLevels.From(card);
        var part = DeviceRow.HeadsetName(parts?.PositionOf(minimum) ?? BatteryPosition.Unspecified);
        string value = part.Length == 0 ? $"{percent}%" : $"{part} {percent}%";
        // A charging case can be lower than an ear that still needs attention.
        string other = charge.Length > 0 && part.Length > 0 && parts?.LowestWarning is { } warn
            ? $" / {DeviceRow.HeadsetName(warn.Position)} {warn.Percent}% {(warn.Critical ? "紧急" : "偏低")}" : "";
        return Tip(card.Title, $"{value}{level}{charge}{other}");
    }

    private static string Tip(string name, string status)
    {
        const string prefix = "PeriDock · ";
        int available = 62 - prefix.Length - 2 - status.Length;
        if (name.Length > available)
        {
            int end = 0;
            while (end < available - 1)
            {
                int next = end + System.Globalization.StringInfo.GetNextTextElementLength(name.AsSpan(end));
                if (next >= available) break;
                end = next;
            }
            name = name[..end] + "…";
        }
        return $"{prefix}{name}  {status}";
    }
}
