using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop.Shell;

internal static class TrayTooltip
{
    internal static string Resolve(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        if (paused) return "PeriDock · 监控已暂停";
        if (DeviceLayout.TrayCard(cards) is not { } card) return "PeriDock · 等待设备连接";
        if (card.Paused) return Tip(card.Title, "已暂停");
        if (!card.Online) return Tip(card.Title, "未连接");

        // The charge status must belong to the same fresh cell as the percentage.
        if (card.ConfirmedBattery is not { Percent: int percent } minimum)
            return Tip(card.Title, "暂无有效电量");

        var charge = minimum.Charge switch
        {
            ChargeState.Charging => " · 充电中",
            ChargeState.Full => " · 已充满",
            _ => ""
        };
        var level = percent <= card.Options.Critical ? " · 电量紧急" :
            percent <= card.Options.Low ? " · 电量偏低" : charge.Length == 0 ? " · 电量正常" : "";
        var part = DeviceRow.HeadsetName(HeadsetLevels.From(card)?.PositionOf(minimum) ?? BatteryPosition.Unspecified);
        string value = part.Length == 0 ? $"{percent}%" : $"{part} {percent}%";
        return Tip(card.Title, $"{value}{level}{charge}");
    }

    private static string Tip(string name, string status)
    {
        const string prefix = "PeriDock · ";
        int available = 62 - prefix.Length - 2 - status.Length;
        if (name.Length > available)
        {
            int end = available - 1;
            if (char.IsHighSurrogate(name[end - 1])) end--;
            name = name[..end] + "…";
        }
        return $"{prefix}{name}  {status}";
    }
}
