using System.Drawing;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop.Shell;

internal enum TrayMark { None, Charging, Full, Paused }

// This value is also the icon cache key. A title change can reuse the same icon.
internal readonly record struct TrayIndicator(int? Percent, AlertSeverity Severity, TrayMark Mark)
{
    internal bool HasSymbol => Mark is TrayMark.Charging or TrayMark.Full || Severity == AlertSeverity.Critical;

    internal Color Background(Color accent) => (Severity, Mark) switch
    {
        (_, TrayMark.Paused) => Color.FromArgb(73, 93, 109),
        (AlertSeverity.Critical, _) => Color.FromArgb(157, 20, 46),
        (AlertSeverity.Low, _) => Color.FromArgb(191, 45, 42),
        (_, TrayMark.Charging or TrayMark.Full) => Color.FromArgb(0, 113, 78),
        _ => accent
    };

    internal static (TrayIndicator Icon, string Tip) Resolve(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        var pause = new TrayIndicator(null, AlertSeverity.None, TrayMark.Paused);
        if (paused) return (pause, "PeriDock · 监控已暂停");
        if (DeviceLayout.TrayCard(cards) is not { } card) return (default, "PeriDock · 等待设备连接");
        if (card.Paused) return (pause, Tip(card.Title, "已暂停"));
        if (!card.Online) return (default, Tip(card.Title, "未连接"));

        // Never pair a percentage with the charge flag of another earbud or an old sample.
        if (card.ConfirmedBattery is not { Percent: int percent } minimum)
            return (default, Tip(card.Title, "暂无有效电量"));

        var severity = percent <= card.Options.Critical ? AlertSeverity.Critical :
            percent <= card.Options.Low ? AlertSeverity.Low : AlertSeverity.None;
        var mark = minimum.Charge switch
        {
            ChargeState.Charging => TrayMark.Charging,
            ChargeState.Full => TrayMark.Full,
            _ => TrayMark.None
        };
        var level = severity switch
        {
            AlertSeverity.Critical => " · 电量紧急",
            AlertSeverity.Low => " · 电量偏低",
            _ => mark == TrayMark.None ? " · 电量正常" : ""
        };
        var charge = mark switch { TrayMark.Charging => " · 充电中", TrayMark.Full => " · 已充满", _ => "" };
        var part = DeviceRow.HeadsetName(HeadsetLevels.From(card)?.PositionOf(minimum) ?? BatteryPosition.Unspecified);
        string value = part.Length == 0 ? $"{percent}%" : $"{part} {percent}%";
        return (new(percent, severity, mark), Tip(card.Title, $"{value}{level}{charge}"));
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
