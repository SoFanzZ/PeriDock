using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

internal sealed record DeviceAction(string Key, string Label, string Icon, bool Enabled = true,
    string Shortcut = "", bool Divider = false);

public sealed partial class PanelViewModel
{
    internal bool FocusConnections { get; private set; }
    internal (string Id, bool Pinned)? PendingHide { get; private set; }
    public bool CanUndoHide => PendingHide.HasValue;

    internal void HiddenNotice(DeviceCard card)
    {
        Message("设备已移到“隐藏”分组。");
        PendingHide = (card.Id, card.Pinned);
        Raise(nameof(CanUndoHide));
    }

    internal IReadOnlyList<DeviceAction> ActionsFor(DeviceRow row)
    {
        if (!Home || renaming != null || reordering != null ||
            !Sections.Any(s => s.Rows.Contains(row))) return [];
        var card = row.Card;
        var paused = card.Options.Paused;
        var canRead = row.CanRetry && !row.HasReleasedChannel && CanRefresh;
        return
        [
            new("details", "查看设备详情", "M8 1 A7 7 0 1 1 7.99 1 M8 7 V12 M8 4.2 V4.5", Shortcut: "Enter"),
            new("retry", "刷新此设备", "M15 7 A7 7 0 1 0 15.1 12 M15 2 V7 H10", canRead),
            new("rename", "重命名", "M1 15 L2 11 L11 2 Q13 0 15 2 Q16 3 14 5 L5 14 Z M10 3 L13 6", Shortcut: "F2"),
            new("driver-settings", row.HasDriver ? "网页驱动设置…" : "添加网页驱动…",
                "M8 1 A7 7 0 1 0 8 15 A7 7 0 1 0 8 1 M1 8 H15 M8 1 C4 4 4 12 8 15 C12 12 12 4 8 1"),
            new("connections", "显示与绑定…", "M6 4 L8 2 A4 4 0 0 1 14 8 L12 10 M10 12 L8 14 A4 4 0 0 1 2 8 L4 6 M5 11 L11 5"),
            new(row.ShowOnTaskbar ? "taskbar-off" : "taskbar-on",
                row.ShowOnTaskbar ? "从任务栏移除" : "在任务栏显示",
                "M3 2 H13 Q15 2 15 4 V12 Q15 14 13 14 H3 Q1 14 1 12 V4 Q1 2 3 2 M1 10 H15 M4 12 H6",
                row.CanSelectTaskbar, Divider: true),
            new("pause", row.PauseText, paused ? "M3 1 L14 8 L3 15 Z" : "M3 2 H6 V14 H3 Z M10 2 H13 V14 H10 Z",
                paused || !row.HasReleasedChannel),
            new(row.SnoozeAction, row.SnoozeLabel, "M8 1 A7 7 0 1 1 7.99 1 M8 4 V8 L11 10",
                row.Snoozed || !card.Options.Muted && !row.Paused && !MonitoringPaused),
            new("visibility", row.HideText, row.Hidden
                ? "M1 8 Q8 -3 15 8 Q8 19 1 8 M8 5.5 A2.5 2.5 0 1 1 7.99 5.5"
                : "M1 1 L15 15 M3 5 L1 8 Q6 15 11 12 M6 3 Q11 2 15 8 L13 11",
                row.CanChangeVisibility)
        ];
    }

    internal bool TryAction(DeviceRow row, DeviceAction action)
    {
        // The card can disappear, move, merge or change state while the popup is open.
        // Never toggle the opposite setting or act on a replacement with the same title.
        if (!action.Enabled || !ActionsFor(row).Contains(action)) return false;
        switch (action.Key)
        {
            case "details": Open(row.Id); break;
            case "rename": BeginRename.Execute(row.Id); break;
            case "driver-settings": Open(row.Id, editDriver: true); break;
            case "connections": Open(row.Id, connections: true); break;
            default: Requested?.Invoke(action.Key, row.Id); break;
        }
        return true;
    }
}
