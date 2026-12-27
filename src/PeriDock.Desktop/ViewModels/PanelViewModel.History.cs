using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record HistoryConnectionChoice(string Key, LinkKind Link, string Label)
{
    public string ModeName { get; init; } = DeviceRow.LinkName(Link);
    public override string ToString() => Label;
}

public sealed partial class PanelViewModel
{
    private BatteryHistory? history;
    private BatteryHistory? CardHistory => HistoryEnabled && !MonitoringPaused && history is { Paused: false } ? history : null;

    private void RefreshCardEstimates()
    {
        foreach (var row in all) row.RefreshEstimate(CardHistory);
    }

    public IReadOnlyList<HistoryPartChoice> HistoryParts { get; private set; } = [];
    public string? HistoryPart
    {
        get => Chart?.Part ?? parked?.Part;
        set
        {
            if (value == null || value == HistoryPart || !HistoryParts.Any(part => part.Key == value)) return;
            DrawHistory(value);
        }
    }
    private int retentionDays = BatteryHistory.DefaultDays;
    private int rangeDays = 1;

    public bool HistoryEnabled { get; private set; }
    public bool HistoryBusy
    {
        get;
        internal set
        {
            if (field == value) return;
            field = value;
            Raise();
            Raise(nameof(HistoryIdle));
            Raise(nameof(CanToggleHistory));
        }
    }
    public bool HistoryIdle => !HistoryBusy;
    public bool HistoryFilePending
    {
        get;
        internal set
        {
            if (field == value) return;
            field = value;
            Raise();
            Raise(nameof(CanToggleHistory));
            Raise(nameof(HistoryOffer));
            Raise(nameof(HistoryStorageHint));
        }
    }
    public bool CanToggleHistory => HistoryIdle && !HistoryFilePending;
    public string HistoryStorageHint => HistoryFilePending ? "如果文件被占用，请先关闭相关程序。" :
        "历史仅保存在本机，关闭后会全部清空。";
    public bool HistoryPaused => history?.Paused == true;
    public string HistoryPauseAction => HistoryPaused ? "恢复记录" : "暂停记录";
    public string HistoryStatus => HistoryPaused ? "记录已暂停，仍按保留时间清理。" : "暂停后会保留已有记录。";
    public bool CanPauseHistory => HistoryEnabled && history != null;
    public bool HistoryToggle
    {
        get => HistoryEnabled;
        set { if (value != HistoryEnabled && CanToggleHistory) Requested?.Invoke("history", null); }
    }
    public bool AllowWeek => retentionDays >= 7;
    public bool AllowMonth => retentionDays >= 30;
    public int RetentionDays => retentionDays;
    public string RetentionLabel => $"保留 {Duration(retentionDays)}";
    public string HistoryOffer => HistoryFilePending ? "记录已关闭。请先到“设置 → 设备与历史”清空以前的本机历史。" :
        $"开启后仅在本机记录所有设备的实测电量，{RetentionLabel}。";
    public bool ShowOverview => !MonitoringPaused && Selected is { ShowValue: true };
    public bool ShowHistoryOffer => !HistoryEnabled && ShowOverview;
    public bool HistoryUnavailable => HistoryEnabled && history == null && ShowOverview;
    public string HistoryRangeHint => AllowMonth ? "" : "查看更长历史，请在“设置 → 设备与历史”延长保留时间。";
    public int HistoryRangeIndex
    {
        get => rangeDays switch { 7 => 1, 30 => 2, _ => 0 };
        set
        {
            int days = value switch { 0 => 1, 1 => 7, 2 => 30, _ => 0 };
            if (days == 0 || days > retentionDays || rangeDays == days) return;
            rangeDays = days;
            Raise();
            DrawHistory();
        }
    }
    public Trend? Chart { get; private set; }
    private (string? Channel, string Part)? parked;

    internal void ParkHistory()
    {
        if (Chart is not { } plot || HistoryBusy) return;
        parked = (plot.ChannelId, plot.Part);
        Timeline = [];
        Raise(nameof(Timeline)); Raise(nameof(ShowTimeline)); Raise(nameof(ShowSingleChart));
        Chart = null;
        Raise(nameof(Chart)); Raise(nameof(ShowHistory));
    }
    public bool ShowHistory => Chart != null;
    public string LiveCaption
    {
        get
        {
            if (Selected is not { HasReading: true } row) return "";
            if (!ShowTimeline && Chart is not { Archived: true }) return row.MinimumPart;
            string mode = HistoryConnections.FirstOrDefault(c => c.Key == row.Card.Device.Id)?.ModeName ?? row.Link;
            return "当前 · " + mode + (row.HasParts ? " · " + row.MinimumPart : "");
        }
    }

    private static string Duration(int days) => days == 1 ? "24 小时" : $"{days} 天";

    internal bool ConfirmHistoryChange(bool enabled, int days, Func<string, bool> ask)
    {
        if (!HistoryEnabled || (enabled && days >= retentionDays)) return true;
        string question = enabled ? $"只保留最近 {Duration(days)}，将删除所有设备更早的本机电量记录。确定缩短保留时间吗？"
            : "关闭后会清空所有设备的本机电量历史。确定关闭吗？";
        if (ask(question)) return true;

        // Restore the toggle after a declined destructive change.
        Raise(nameof(HistoryEnabled)); Raise(nameof(HistoryToggle));
        return false;
    }

    public void SetHistory(BatteryHistory? book, bool enabled, int days)
    {
        history = book;
        HistoryEnabled = enabled;
        RefreshCardEstimates();
        retentionDays = days;
        if (rangeDays > days) rangeDays = days;
        Raise(nameof(HistoryEnabled)); Raise(nameof(HistoryToggle));
        Raise(nameof(HistoryPaused)); Raise(nameof(HistoryPauseAction)); Raise(nameof(HistoryStatus));
        Raise(nameof(CanPauseHistory));
        Raise(nameof(AllowWeek)); Raise(nameof(AllowMonth));
        Raise(nameof(RetentionDays)); Raise(nameof(RetentionLabel)); Raise(nameof(HistoryOffer)); Raise(nameof(HistoryRangeHint));
        Raise(nameof(HistoryRangeIndex));
        DrawHistory();
    }

    public IReadOnlyList<HistoryConnectionChoice> HistoryConnections { get; private set; } = [];
    public bool CanChooseHistoryConnection => HistoryConnections.Count > 1;
    public string? HistoryConnection
    {
        get => Chart?.ChannelId ?? parked?.Channel;
        set
        {
            if (value == null || value == HistoryConnection || !HistoryConnections.Any(c => c.Key == value)) return;
            DrawHistory(preferredConnection: value);
        }
    }

    private List<HistoryConnectionChoice> ConnectionsForHistory(DeviceCard card, BatteryHistory book)
    {
        // Preserve duplicate-mode numbers from the binding list, including modes
        // which have no recorded samples and therefore aren't in this picker.
        var choices = new List<HistoryConnectionChoice>();
        var active = card.Device.Id;
        foreach (var mode in BoundModes)
        {
            if (mode.Id == active) choices.Insert(0, new(mode.Id, mode.Link, $"{mode.Name} · 当前连接") { ModeName = mode.Name });
            else if (book.HasRecordedParts(mode.Id)) choices.Add(new(mode.Id, mode.Link, $"{mode.Name} · 历史记录") { ModeName = mode.Name });
        }
        if (choices.Count < 2 || choices[0].Key != active) choices.Clear();
        return choices;
    }

    private void DrawHistory(string? preferredPart = null, string? preferredConnection = null)
    {
        // A real mode switch returns to the current connection. Keep an explicit
        // archive selection across repaints and period changes only while still bound.
        IReadOnlyList<HistoryConnectionChoice> connections = [];
        Trend? next = null;
        if (HistoryEnabled && ShowOverview && Selected is { } row && history != null)
        {
            var card = row.Card;
            if (card.CanSplit) connections = ConnectionsForHistory(card, history);
            if (HistoryConnections.Count > 0 && HistoryConnections[0].Key == card.Device.Id)
                preferredConnection ??= HistoryConnection;
            var archive = connections.FirstOrDefault(c => c.Key == preferredConnection && c.Key != card.Device.Id);
            if (HistoryConnection == (archive?.Key ?? card.Device.Id))
                preferredPart ??= HistoryPart;
            if (archive != null)
                next = Trend.FromArchive(history, archive, card.Device.Kind, renderedAt, rangeDays, preferredPart);
            next ??= Trend.Create(history, row, renderedAt, rangeDays, archive == null ? preferredPart : null);
        }
        parked = null;
        Chart = next;
        if (!HistoryConnections.SequenceEqual(connections))
        {
            HistoryConnections = connections;
            Raise(nameof(HistoryConnections)); Raise(nameof(CanChooseHistoryConnection));
        }
        UpdateTimeline();
        Raise(nameof(HistoryConnection));
        var parts = Chart?.Choices ?? [];
        if (!HistoryParts.SequenceEqual(parts))
        {
            HistoryParts = parts;
            Raise(nameof(HistoryParts));
        }
        Raise(nameof(HistoryPart));
        Raise(nameof(LiveCaption));
        Raise(nameof(Chart)); Raise(nameof(ShowHistory)); Raise(nameof(ShowOverview));
        Raise(nameof(ShowHistoryOffer)); Raise(nameof(HistoryUnavailable));
    }
}
