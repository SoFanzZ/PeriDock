using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Desktop.ViewModels;

public sealed class ActionCommand(Action<object?> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute(parameter);
}

public sealed partial class PanelViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<string, string?>? Requested;
    public ICommand Do { get; }
    public TaskbarEditor TaskbarEditor { get; } = new();
    public ICommand TaskbarEarlier { get; }
    public ICommand TaskbarLater { get; }
    public ICommand SelectDevice { get; }
    public ICommand BeginRename { get; }
    public ICommand OpenDriver { get; }
    public ICommand OpenLowest { get; }
    public ICommand DismissNotice { get; }
    public ICommand RestoreInterface { get; }
    public PanelViewModel()
    {
        Do = new ActionCommand(o => Requested?.Invoke(o as string ?? "", Selected?.Id));
        TaskbarEarlier = new ActionCommand(o => Requested?.Invoke("taskbar-earlier", o as string));
        TaskbarLater = new ActionCommand(o => Requested?.Invoke("taskbar-later", o as string));
        SelectDevice = new ActionCommand(o => { if (o is DeviceRow row) Open(row.Id); });
        BeginRename = new ActionCommand(o =>
        {
            if (!Home || reordering != null || o is not string id || all.FirstOrDefault(r => r.Id == id) is not { } row) return;
            CancelRename();
            renaming = row;
            row.Rename = new DeviceRename(row, () => Requested?.Invoke("rename", id), () => CancelRename());
        });
        OpenDriver = new ActionCommand(o =>
        {
            if (!Home || o is not string id || all.FirstOrDefault(r => r.Id == id) is not { } row) return;
            if (row.HasReleasedChannel)
            {
                if (row.ReleasedInterfaces.Take(2).Count() == 1) Requested?.Invoke("restore-card", row.Id);
                else Open(row.Id);
            }
            else if (row.HasDriver) Requested?.Invoke("driver", row.Id);
            else Open(row.Id, editDriver: true);
        });
        OpenLowest = new ActionCommand(_ => { if (Home && Lowest is { } row) Open(row.Id); });
        DismissNotice = new ActionCommand(_ => Message(""));
        RestoreInterface = new ActionCommand(o =>
        {
            if (o is ReleasedInterface item && Selected?.ReleasedInterfaces.Any(x => x.ChannelId == item.ChannelId) == true)
                Requested?.Invoke("restore-interface", item.ChannelId);
        });
    }

    private List<DeviceRow> all = [];
    private DeviceRow? renaming;
    internal DeviceRow? Renaming => renaming;
    private const string InvalidAlias = "别名最多 60 个字符，不能包含控制字符。";
    public IReadOnlyList<DeviceRow> Rows { get; private set; } = [];
    public IReadOnlyList<DeviceRow> TaskbarChoices { get; private set; } = [];
    public event Action<bool>? TaskbarStyleChanged;
    public event Action<string, int?>? TaskbarColorChanged;
    public bool TransparentTaskbar
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Raise();
            TaskbarStyleChanged?.Invoke(value);
        }
    } = true;
    public string TaskbarLabel => TaskbarChoices.Count(r => r.ShowOnTaskbar) is > 0 and var n ? $"已选 {n} 台" : "选择设备";
    public string TaskbarHint => TaskbarChoices.Count == 0 ? "连接外设后，可在这里选择要显示的设备。" :
        TaskbarChoices.Any(r => r.ShowOnTaskbar) ? taskbarStatus : "可多选，勾选即生效。仅显示在线设备的有效电量。";
    private string taskbarStatus = "等待有效电量。";

    internal void SetTaskbarStatus(string status)
    {
        if (taskbarStatus == status) return;
        taskbarStatus = status;
        Raise(nameof(TaskbarHint));
    }
    public IReadOnlyList<DeviceRow> Others => all.Where(r => r.Id != Selected?.Id).ToList();
    public DeviceRow? Selected { get; private set; }
    public bool Home => Selected is null && !SettingsOpen;
    public bool Details => Selected is not null;
    public bool SettingsOpen { get; private set; }
    public bool BackupAliases { get; set; }
    public bool BackupBusy
    {
        get;
        internal set { field = value; Raise(nameof(CanTransfer)); }
    }
    public bool CanTransfer => !BackupBusy;
    internal SettingsRestore? RestorePreview
    {
        get;
        set { field = value; Raise(nameof(ShowRestorePreview)); Raise(nameof(RestoreSummary)); }
    }
    public bool ShowRestorePreview => RestorePreview != null;
    public string RestoreSummary => RestorePreview is not { } p ? "" :
        $"{ThemePalette.For(p.Theme).Name}  ·  {(p.Sort == ListOrder.Custom ? "自定义顺序" : "电量优先")}  ·  {(p.Transparent ? "透明挂件" : "有底色挂件")}\n" +
        $"匹配 {p.Matched} 台，更改 {p.Changed} 台，跳过 {p.Skipped} 台。\n" +
        $"匹配设备中将隐藏 {p.Hidden} 台、静音 {p.Muted} 台。{(p.IncludesAliases ? "将覆盖匹配设备的别名。" : "保留现有别名。")}";
    private void ResetBackup()
    {
        RestorePreview = null;
        BackupAliases = false;
        Raise(nameof(BackupAliases));
    }
    internal bool FocusUpdates { get; private set; }
    public bool Manage { get; private set; }
    public bool ShowPlaceholder => all.Count == 0;
    public bool Empty => Rows.Count == 0 && (!Busy || MonitoringPaused);
    public bool Busy { get; private set; } = true;
    public bool CanRefresh => !Busy && !MonitoringPaused;
    private bool HasHiddenRows => !Manage && Rows.Count == 0 && all.Any(row => row.Hidden);
    public string EmptyTitle => MonitoringPaused ? "外设监控已暂停" :
        HasHiddenRows ? "列表里没有可见设备" : "还没有可显示的外设";
    public string EmptyHint => MonitoringPaused ? "恢复后将重新检查设备连接。" :
        HasHiddenRows ? "有设备已隐藏，可在管理页取消隐藏。" : "连接蓝牙外设或插入接收器，按 F5 刷新。";
    public string EmptyAction => MonitoringPaused ? "恢复监控" : HasHiddenRows ? "查看隐藏设备" : "打开蓝牙设置";
    public string EmptyCommand => MonitoringPaused ? "pause-all" : HasHiddenRows ? "all" : "bluetooth";
    private bool startup;
    public bool Startup
    {
        get => startup;
        set
        {
            if (value != startup && StartupAvailable) Requested?.Invoke(value ? "startup-on" : "startup-off", null);
        }
    }
    public bool StartupAvailable { get; private set; } = true;
    internal void ReadStartup(Func<bool> read)
    {
        try { startup = read(); StartupAvailable = true; }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            StartupAvailable = false;
            Message("暂时无法读取 Windows 启动项，请检查系统权限。");
        }
        Raise(nameof(Startup)); Raise(nameof(StartupAvailable));
    }
    private ThemePalette theme = ThemePalette.For(ColorTheme.Jade);
    public event Action<ThemePalette>? ThemeChanged;
    public static IReadOnlyList<ThemePalette> Themes => ThemePalette.All;
    public ThemePalette Theme
    {
        get => theme;
        set
        {
            if (value == null || theme == value) return;
            theme = value;
            Raise();
            ThemeChanged?.Invoke(theme);
        }
    }
    public bool CustomOrder { get; set; }
    public string SortLabel => CustomOrder ? "自定义顺序" : "电量优先";
    public string Heading => Manage ? "管理设备" : "我的外设";
    public string ManageLabel => Manage ? "返回面板" : "管理设备";
    private string summary = "尚未发现设备";
    private DeviceRow? lowest;
    public DeviceRow? Lowest => MonitoringPaused || Manage ? null : lowest;
    public bool HasLowest => Lowest != null;
    public string LowestHint => Lowest is { } row ? $"查看最低电量设备 · {row.Title} {row.Value}" : "";
    public bool MonitoringPaused { get; private set; }
    public string Summary => MonitoringPaused ? $"{Rows.Count} 台设备  ·  全部监控已暂停" :
        Busy ? "正在检查设备连接…" : summary;
    public string PauseLabel => MonitoringPaused ? "恢复监控" : "暂停全部";
    public string PauseGlyph => MonitoringPaused ? "M3,1 L13,7 L3,13 Z" : "M2,1 H6 V13 H2 Z M9,1 H13 V13 H9 Z";
    public string Notice { get; private set; } = "";
    public bool HasNotice => Notice.Length > 0;
    public string Alias { get; set; } = "";
    public bool FocusDriver { get; private set; }
    private string driverUrl = "";
    public string DriverUrl
    {
        get => driverUrl;
        set
        {
            if (driverUrl == value) return;
            driverUrl = value;
            Raise();
            Raise(nameof(CanOpenDriver));
        }
    }
    public bool CanOpenDriver => !string.IsNullOrWhiteSpace(DriverUrl) || Selected?.DefaultDriver != null;
    internal string? CustomDriver => string.IsNullOrWhiteSpace(DriverUrl) ? null : DriverUrl.Trim();
    public string Low { get; set; } = "";
    public string Critical { get; set; } = "";
    public string Order { get; set; } = "";
    public bool Muted { get; set; }
    public int ChargeTargetIndex { get; set; }
    public bool CanMerge => Others.Count > 0;
    public string? MergeId
    {
        get;
        set { if (field != value) { field = value; Raise(); } }
    }
    private DeviceCard? suggestion;
    public bool HasSuggestion => suggestion != null;
    public string AssociationHint => suggestion is not { } other ? "" :
        $"可能是同一台外设  ·  {other.Title}（{DeviceRow.LinkName(other.Device.Link)}）";

    private void UpdateSuggestion()
    {
        suggestion = Selected == null ? null : DeviceAssociations.Suggest(Selected.Card, all.Select(r => r.Card));
        Raise(nameof(HasSuggestion)); Raise(nameof(AssociationHint));
    }

    public void SelectSuggestion()
    {
        UpdateSuggestion();
        if (suggestion != null) MergeId = suggestion.Id;
    }
    private BatteryHistory? history;
    private DateTimeOffset renderedAt;
    private int partIndex;
    private int retentionDays = BatteryHistory.DefaultDays;
    private int rangeDays = 1;
    public bool HistoryEnabled { get; private set; }
    public bool HistoryPaused => history?.Paused == true;
    public string HistoryPauseAction => HistoryPaused ? "恢复记录" : "暂停记录";
    public string HistoryStatus => HistoryPaused ? "记录已暂停，仍按保留时间清理。" : "暂停后会保留已有记录。";
    public bool CanPauseHistory => HistoryEnabled && history != null;
    public bool HistoryToggle
    {
        get => HistoryEnabled;
        set { if (value != HistoryEnabled) Requested?.Invoke("history", null); }
    }
    public bool AllowWeek => retentionDays >= 7;
    public bool AllowMonth => retentionDays >= 30;
    public int RetentionDays => retentionDays;
    public string RetentionLabel => $"保留 {Duration(retentionDays)}";
    public string HistoryOffer => $"开启后仅在本机记录所有设备的实测电量，{RetentionLabel}。";
    public bool ShowHistoryOffer => !HistoryEnabled && !MonitoringPaused && Selected is { Online: true };
    public bool HistoryUnavailable => HistoryEnabled && history == null && !MonitoringPaused && Selected is { Online: true };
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
    public bool ShowHistory => Chart != null;
    public bool InspectDevice
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            if (!value) SetDiagnostic("");
            Raise();
        }
    }

    public bool IncludeHardware
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            SetDiagnostic("");
            Raise();
        }
    }

    public int ProblemIndex
    {
        get;
        set
        {
            if (field == value || value is < 0 or > 3) return;
            field = value;
            SetDiagnostic("");
            Raise();
            Raise(nameof(Troubleshooting));
        }
    } = 1;

    public string Troubleshooting => (DiagnosticProblem)ProblemIndex switch
    {
        DiagnosticProblem.NotFound => "先查看隐藏组和已合并的连接。确认系统已识别设备，再唤醒外设并点重试。",
        DiagnosticProblem.Accuracy => "核对连接、对应电池和时间。关闭厂商工具后刷新，再分时与官方读数对照。",
        DiagnosticProblem.Disconnects => "分别记录睡眠、唤醒和重新插拔时的状态。接收器仍在不代表鼠标在线。",
        _ => Selected is { } row && !row.HasReading ? row.Explanation :
            "检查读数来源和最近成功时间。若使用网页驱动，请先关闭页面并恢复监控。"
    };
    public string DiagnosticPreview { get; private set; } = "";
    public bool PreviewVisible => DiagnosticPreview.Length > 0;

    public void SetPaused(bool paused)
    {
        if (MonitoringPaused == paused) return;
        MonitoringPaused = paused;
        if (paused) lowest = null;
        DrawHistory();
        Raise(nameof(MonitoringPaused)); Raise(nameof(Summary)); Raise(nameof(PauseLabel)); Raise(nameof(PauseGlyph));
        Raise(nameof(CanRefresh)); Raise(nameof(Empty));
        RefreshListActions();
    }

    public void SetDiagnostic(string value)
    {
        DiagnosticPreview = value;
        Raise(nameof(DiagnosticPreview)); Raise(nameof(PreviewVisible));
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

    public void ChangeTrend(bool changePart)
    {
        if (changePart)
        {
            partIndex++;
            DrawHistory();
        }
        else HistoryRangeIndex = rangeDays >= retentionDays ? 0 : HistoryRangeIndex + 1;
    }

    private void DrawHistory()
    {
        Chart = HistoryEnabled && !MonitoringPaused && Selected is { Online: true } && history != null
            ? Trend.Create(history, Selected, renderedAt, partIndex, rangeDays) : null;
        Raise(nameof(Chart)); Raise(nameof(ShowHistory));
        Raise(nameof(ShowHistoryOffer)); Raise(nameof(HistoryUnavailable));
    }

    public static string Version => AppVersion.Current;
    public UpdateViewModel Updates { get; } = new(AppVersion.Current, TimeProvider.System);

    private void ChangeTaskbar(string id, bool enabled) => Requested?.Invoke(enabled ? "taskbar-on" : "taskbar-off", id);
    private void ChangeTaskbarColor(string id, int? color) => TaskbarColorChanged?.Invoke(id, color);

    public void Display(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, bool custom)
    {
        renderedAt = now;
        CustomOrder = custom;
        // Keep WPF item containers, focus and in-progress edits when only telemetry changes.
        if (cards.Count == all.Count && all.Select(r => r.Id).SequenceEqual(cards.Select(c => c.Id)))
        {
            for (int i = 0; i < cards.Count; i++) all[i].Update(cards[i], now);
        }
        else
        {
            var existing = all.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var next = new List<DeviceRow>(cards.Count);
            foreach (var card in cards)
            {
                if (existing.TryGetValue(card.Id, out var row)) row.Update(card, now);
                else row = new DeviceRow(card, now)
                {
                    TaskbarRequested = ChangeTaskbar,
                    TaskbarColorRequested = ChangeTaskbarColor
                };
                next.Add(row);
            }
            all = next;
            if (Selected is { } old) Selected = all.FirstOrDefault(r => r.Id == old.Id);
            if (MergeId != null && (Selected == null || all.All(r => r.Id != MergeId))) MergeId = null;
            Raise(nameof(Others)); Raise(nameof(CanMerge)); Raise(nameof(MergeId));
        }
        UpdateRows();
        UpdateSuggestion();
        DrawHistory();
        Raise(nameof(CanOpenDriver));
        Raise(nameof(Troubleshooting));
        Raise(nameof(Selected)); Raise(nameof(CustomOrder)); Raise(nameof(SortLabel));
        Raise(nameof(Home)); Raise(nameof(Details));
    }

    public void Working(bool value)
    {
        if (Busy == value) return;
        Busy = value;
        Raise(nameof(Busy)); Raise(nameof(CanRefresh)); Raise(nameof(Empty)); Raise(nameof(Summary));
    }

    private void UpdateRows()
    {
        static bool OnPanel(DeviceRow r) => r.Card.PanelGroup != PanelGroup.Hidden;
        IReadOnlyList<DeviceRow> visible = Manage ? all : all.Where(OnPanel).ToArray();
        if (SettingsOpen)
        {
            var choices = all.Where(r => r.ShowOnTaskbar || !r.Hidden && !r.Card.UnnamedUsb)
                .OrderBy(r => r.Card.Options.TaskbarRank ?? int.MaxValue).ThenBy(r => r.Card.Options.Order)
                .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray();
            if (!TaskbarChoices.SequenceEqual(choices))
            {
                TaskbarChoices = choices;
                Raise(nameof(TaskbarChoices));
            }
            Raise(nameof(TaskbarLabel)); Raise(nameof(TaskbarHint));
        }
        if (renaming != null && !all.Contains(renaming)) EndRename();
        // Keep the existing input control (including IME composition) during battery-driven reorders.
        if (!Rows.SequenceEqual(visible) &&
            (renaming == null || Rows.Count != visible.Count || !Rows.ToHashSet().SetEquals(visible)))
        {
            Rows = visible;
            Raise(nameof(Rows));
        }
        UpdateSections();
        // This shortcut follows the visible list, even when the user has pinned a different tray device.
        lowest = null;
        int connected = 0, low = 0;
        foreach (var row in Rows)
        {
            if (!row.Online) continue;
            connected++;
            if (row.Percent is not int level) continue;
            if (!MonitoringPaused && (lowest == null || level < lowest.Percent)) lowest = row;
            if (row.IsLow) low++;
        }
        summary = Manage ? $"共 {Rows.Count} 台  ·  含隐藏及暂未适配的设备" :
            $"{Rows.Count} 台设备  ·  {connected} 台已连接" + (low > 0 ? $"  ·  {low} 台低电量" : "");
        Raise(nameof(Summary)); Raise(nameof(Empty)); Raise(nameof(ShowPlaceholder));
        RefreshListActions();
    }

    private void RefreshListActions()
    {
        Raise(nameof(Lowest)); Raise(nameof(HasLowest)); Raise(nameof(LowestHint));
        Raise(nameof(EmptyTitle)); Raise(nameof(EmptyHint)); Raise(nameof(EmptyAction)); Raise(nameof(EmptyCommand));
    }

    public void Message(string message)
    {
        Notice = message;
        Raise(nameof(Notice)); Raise(nameof(HasNotice));
    }

    public void Open(string id, bool editDriver = false)
    {
        if (all.FirstOrDefault(r => r.Id == id) is not { } selected) return;
        Updates.CancelManualCheck();
        CancelRename();
        TaskbarEditor.Finish(false);
        Selected = selected;
        partIndex = 0;
        InspectDevice = IncludeHardware = false;
        ProblemIndex = 1;
        SetDiagnostic("");
        DrawHistory();
        SettingsOpen = false;
        ResetBackup();
        var settings = selected.Card.Options;
        Alias = settings.Alias ?? "";
        FocusDriver = editDriver;
        DriverUrl = settings.DriverUrl ?? "";
        Low = settings.Low.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Critical = settings.Critical.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Order = settings.Order.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Muted = settings.Muted;
        ChargeTargetIndex = settings.ChargeTarget switch { 80 => 1, 90 => 2, 100 => 3, _ => 0 };
        MergeId = null;
        UpdateSuggestion();
        Message("");
        RaiseAll();
    }

    public bool TryEdit(out DeviceSettings result)
    {
        result = Selected?.Card.Options ?? new();
        if (CustomDriver is { } address && !DriverAddress.TryParse(address, out _))
        {
            Message(DriverLauncher.InvalidAddress);
            return false;
        }
        if (!int.TryParse(Low, out int low) || !int.TryParse(Critical, out int critical) ||
            !int.TryParse(Order, out int order)) return InvalidSettings();
        result = result.WithAlias(Alias) with { Low = low, Critical = critical, Order = order, Muted = Muted,
            ChargeTarget = ChargeTargetIndex switch { 1 => 80, 2 => 90, 3 => 100, _ => 0 },
            DriverUrl = CustomDriver };
        return result.IsValid || InvalidSettings();
    }

    internal bool CancelRename()
    {
        if (renaming == null) return false;
        EndRename();
        UpdateRows();
        return true;
    }

    private void EndRename()
    {
        var row = renaming;
        renaming = null;
        if (row != null) row.Rename = null;
        if (Notice == InvalidAlias) Message("");
    }

    internal bool CommitRename(string id, DeviceCard? current, Action<string, DeviceSettings> save)
    {
        if (renaming?.Id != id || renaming.Rename is not { } draft) return false;
        if (current?.Id != id)
        {
            CancelRename();
            Message("设备列表已更新，请重新选择要改名的设备。");
            return false;
        }
        // An untouched default name must continue to follow the device, including after a link change.
        var updated = current.Options.WithAlias(draft.Text);
        if (draft.Text == draft.Original || updated == current.Options)
        {
            CancelRename();
            return false;
        }
        if (!updated.IsValid)
        {
            Message(InvalidAlias);
            return false;
        }
        save(id, updated);
        CancelRename();
        return true;
    }

    private bool InvalidSettings()
    {
        Message("请检查别名和顺序（0–9999）。紧急阈值需低于低电阈值，低电阈值最大 95%。");
        return false;
    }

    public void Navigate(bool settings = false, bool? manage = null, bool focusUpdates = false)
    {
        TaskbarEditor.Finish(false);
        if (!settings) Updates.CancelManualCheck();
        CancelRename();
        Selected = null;
        suggestion = null;
        FocusDriver = false;
        DriverUrl = "";
        Chart = null;
        InspectDevice = IncludeHardware = false;
        SetDiagnostic("");
        SettingsOpen = settings;
        ResetBackup();
        FocusUpdates = settings && focusUpdates;
        Manage = manage ?? Manage;
        Message("");
        UpdateRows();
        RaiseAll();
    }

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void RaiseAll() => Raise(string.Empty);
}
