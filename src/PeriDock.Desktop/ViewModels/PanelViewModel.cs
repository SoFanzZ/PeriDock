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
    internal event Action<DriverIntent>? DriverRequested;
    internal event Action<PreviewIntent>? PreviewRequested;
    public ICommand ChangePreview { get; }
    public ICommand InspectNearby { get; }
    public ICommand ReadFirmware { get; }
    public ICommand DiscardTemplate { get; }
    public ICommand Do { get; }
    public TaskbarEditor TaskbarEditor { get; } = new();
    public ICommand TaskbarEarlier { get; }
    public ICommand TaskbarLater { get; }
    public ICommand SelectDevice { get; }
    public ICommand BeginRename { get; }
    public ICommand OpenDriver { get; }
    public ICommand OpenSelectedDriver { get; }
    public ICommand OpenDriverInterface { get; }
    public ICommand OpenLowest { get; }
    public ICommand DismissNotice { get; }
    public ICommand RestoreInterface { get; }
    public ICommand DetachConnection { get; }
    public PanelViewModel() : this(TimeProvider.System) { }

    internal PanelViewModel(TimeProvider updateClock)
    {
        Updates = new(AppVersion.Current, updateClock);
        RestoreSections(new());
        Do = new ActionCommand(o => Requested?.Invoke(o as string ?? "", Selected?.Id));
        InspectNearby = new ActionCommand(row => Inspect(InspectionKind.NearbyEarbuds, row));
        ReadFirmware = new ActionCommand(row => Inspect(InspectionKind.Firmware, row));
        DiscardTemplate = new ActionCommand(_ => SetReminderDefaults(defaults));
        ChangePreview = new ActionCommand(o =>
        {
            if (o is not PreviewIntent intent || Selected is not { } selected ||
                intent.Remember && !ReadingPreferencesWritable || !selected.AcceptsPreview(intent))
                Message("设备连接已变化，请重新确认。");
            else if (intent.Enable && HasDraft && selected.Card.Channels.Any(c => c.Device.Id == intent.Channel &&
                c.Device is { ReceiverSlots: > 0, FixedReceiverRoles: false }))
                Message("试读可能切换配对设备。请先保存或放弃本页修改，再试读。");
            else PreviewRequested?.Invoke(intent);
        });
        TaskbarEarlier = new ActionCommand(o => Requested?.Invoke("taskbar-earlier", o as string));
        TaskbarLater = new ActionCommand(o => Requested?.Invoke("taskbar-later", o as string));
        SelectDevice = new ActionCommand(o => { if (o is DeviceRow row) Open(row.Id); });
        BeginRename = new ActionCommand(o =>
        {
            if (!Home || reordering != null || o is not string id || all.FirstOrDefault(r => r.Id == id) is not { } row ||
                !CanLeaveRename()) return;
            CancelRename();
            EndUsbSearch();
            renaming = row;
            ClearHomeAssociation();
            renameSection = Grouped ? sections.FirstOrDefault(s => s.Members.Contains(row)) : null;
            row.Rename = new DeviceRename(row, () => Requested?.Invoke("rename", row.Id), () => CancelRename());
            Raise(nameof(ShowSearchButton));
            Raise(nameof(CanFindUsb));
        });
        OpenDriver = new ActionCommand(o =>
        {
            if (!Home || o is not string id || all.FirstOrDefault(r => r.Id == id) is not { } row) return;
            if (row.HasReleasedChannel)
            {
                if (row.ReleasedInterfaces.Take(2).Count() == 1) DriverRequested?.Invoke(new(DriverAction.Restore, row.Card));
                else Open(row.Id);
            }
            else if (row.HasDriver && row.OpenDriverDirectly) DriverRequested?.Invoke(new(DriverAction.Open, row.Card));
            else Open(row.Id, editDriver: true);
        });
        OpenSelectedDriver = new ActionCommand(_ =>
        {
            if (CanOpenDriver && Selected is { } row && !row.ChooseDriverInterface)
                DriverRequested?.Invoke(new(DriverAction.Open, row.Card));
        });
        OpenDriverInterface = new ActionCommand(o =>
        {
            if (o is DriverInterface choice && CanOpenDriver && Selected?.DriverInterfaces.Contains(choice) == true)
                DriverRequested?.Invoke(new(DriverAction.Open, Selected.Card, choice.ChannelId));
            else Message("连接已变化，请重新选择接口。");
        });
        OpenLowest = new ActionCommand(_ => { if (Home && Lowest is { } row) Open(row.Id); });
        DismissNotice = new ActionCommand(_ => Message(""));
        RestoreInterface = new ActionCommand(o =>
        {
            if (o is ReleasedInterface item && Selected?.ReleasedInterfaces.Contains(item) == true)
                DriverRequested?.Invoke(new(DriverAction.Restore, Selected.Card, item.ChannelId));
            else Message("连接已变化，请重新选择接口。");
        });
        DetachConnection = new ActionCommand(o =>
        {
            if (o is BoundModeRow { CanDetach: true } mode && BoundModes.Contains(mode) && CanLeaveDetails())
                Requested?.Invoke("detach", mode.Id);
        });
    }

    private List<DeviceRow> all = [];
    internal bool DriverCommandCurrent(DeviceCard current) =>
        all.FirstOrDefault(row => row.Id == current.Id) is { } shown &&
        DriverHandoff.SameCommand(shown.Card, current);
    private DeviceRow? renaming;
    private DeviceSection? renameSection;
    internal DeviceRow? Renaming => renaming;
    internal bool HasRenameDraft => renaming?.Rename is { } draft && draft.Text != draft.Original;
    private const string RenameConflict = "设备或名称已变化，请取消后重新编辑。";
    private const string InvalidAlias = "别名最多 60 个字符，不能包含控制字符。";
    private const string FinishRename = "请先按 Enter 保存名称，或按 Esc 取消重命名。";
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
        TaskbarChoices.Any(r => r.ShowOnTaskbar) ? taskbarStatus : "可多选，勾选后显示在线设备的有效电量。";
    private string taskbarStatus = "等待有效电量。";

    internal void SetTaskbarStatus(string status)
    {
        if (taskbarStatus == status) return;
        taskbarStatus = status;
        Raise(nameof(TaskbarHint));
    }
    public DeviceRow? Selected { get; private set; }
    internal Func<Windows.Shell.NotificationBlock>? ReadNotificationBlock { get; init; }
    internal void RefreshNotificationBlock()
    {
        if (Selected is { } row && ReadNotificationBlock != null)
            row.Block = ReadNotificationBlock();
    }
    public bool Home => Selected is null && !SettingsOpen;
    public bool Details => Selected is not null;
    public bool SettingsOpen { get; private set; }
    public bool BackupAliases { get; set; }
    public bool BackupReminders { get; set; } = true;
    public bool BackupBusy
    {
        get;
        internal set { field = value; Raise(nameof(CanTransfer)); }
    }
    public bool CanTransfer => !BackupBusy;
    internal SettingsRestore? RestorePreview
    {
        get;
        set { field = value; Raise(nameof(RestoreSummary)); Raise(nameof(ShowRestorePreview)); }
    }
    public bool ShowRestorePreview => RestorePreview != null;
    public string RestoreSummary => RestorePreview is not { } p ? "" :
        $"{ThemePalette.For(p.Theme).Name}  ·  {(p.Sort == ListOrder.Custom ? "自定义顺序" : "电量优先")}  ·  {(p.Transparent ? "透明挂件" : "有底色挂件")}\n" +
        $"匹配 {p.Matched} 台，更改 {p.Changed} 台，跳过 {p.Skipped} 台。\n" +
        $"恢复后隐藏 {p.Hidden} 台，静音 {p.Muted} 台。\n" +
        (p.PinSkipped ? "未能唯一匹配原固定设备，已跳过该固定项。\n" :
            p.RevealPinned ? "为显示固定的托盘提示，将取消隐藏该设备。\n" :
            p.PinCleared ? "将取消固定托盘提示。\n" :
            p.PinChanged ? "将按当前绑定关系恢复托盘固定。\n" : "") +
        (p.GroupedConflicts ? "多条记录对应同一组，仅采用组本身的设置，其余跳过。\n" : "") +
        (p.Reminders is { } template ? $"默认低电 {template.Low}%，紧急 {template.Critical}%。\n" : "") +
        (p.IncludesAliases ? "将覆盖匹配设备的别名。" : "保留现有别名。");
    private void ResetBackup()
    {
        CloseOld();
        RestorePreview = null;
        DismissPoint();
        BackupAliases = false;
        Raise(nameof(BackupAliases));
        BackupReminders = true;
        Raise(nameof(BackupReminders));
    }
    internal bool FocusUpdates { get; private set; }
    internal bool FocusTaskbar { get; private set; }
    internal bool FocusDiagnostics { get; private set; }

    internal bool OpenTaskbarSettings() => OpenSettingsSection(diagnostics: false);
    internal bool OpenDiagnosticSettings() => OpenSettingsSection(diagnostics: true);

    private bool OpenSettingsSection(bool diagnostics)
    {
        if (!CanLeaveDetails() || BackupBusy) return false;
        if (renaming != null)
        {
            Message(FinishRename);
            return false;
        }
        // A second request while scrolling through settings must not discard
        // the position draft or reset other in-progress previews.
        if (!SettingsOpen) Navigate(settings: true);
        FocusUpdates = false;
        FocusTaskbar = !diagnostics;
        FocusDiagnostics = diagnostics;
        Raise(diagnostics ? nameof(FocusDiagnostics) : nameof(FocusTaskbar));
        return true;
    }

    internal void TaskbarRevealed() => FocusTaskbar = false;
    internal void DiagnosticsRevealed() => FocusDiagnostics = false;
    public bool Manage { get; private set; }
    public bool ShowPlaceholder => Searching || FindingUsb ? Rows.Count == 0 : all.Count == 0;
    public bool ShowDiscoveryActions => Home && !Manage && !MonitoringPaused && !Searching && !FindingUsb && all.Count == 0;
    public bool Empty => Rows.Count == 0 && (!Busy || MonitoringPaused);
    public bool Busy { get; private set; } = true;
    public bool CanRefresh => !Busy && !MonitoringPaused;
    private bool HasHiddenRows => Grouped && Rows.Count == 0 && all.Count > 0;
    public string EmptyTitle => FindingUsb ? "等待 USB 设备接入" :
        Searching && HasSearchText ? "没有匹配的设备" : MonitoringPaused ? "外设监控已暂停" :
        HasHiddenRows ? "列表里没有可见设备" : "还没有可显示的外设";
    public string EmptyHint => FindingUsb ? "请插入外设的数据线或接收器。\n如果已连接，拔下后等几秒再插回。" :
        Searching && HasSearchText ? "可尝试设备原名、别名、类型或连接方式。" :
        MonitoringPaused ? "恢复后将重新检查设备连接。" :
        HasHiddenRows ? HiddenGuide : "连接外设后会自动检查，也可按 F5 刷新。";
    public string EmptyAction => FindingUsb ? "重新检查连接" : Searching && HasSearchText ? "清除搜索" :
        MonitoringPaused ? "恢复监控" : HasHiddenRows ? "查看隐藏设备" : "打开蓝牙设置";
    public string EmptyCommand => FindingUsb ? "refresh" : Searching && HasSearchText ? "clear-search" :
        MonitoringPaused ? "pause-all" : HasHiddenRows ? "all" : "bluetooth";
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
    public string StartupNote { get; private set; } = "登录 Windows 后在托盘启动";
    internal void ReadStartup(Func<bool> read, Func<string?>? other = null)
    {
        try
        {
            startup = read();
            StartupAvailable = true;
            StartupNote = !startup && other?.Invoke() is { } path
                ? $"开机仍启动另一份程序。开启此项可切换到当前版本。\n{path}" : "登录 Windows 后在托盘启动";
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            StartupAvailable = false;
            StartupNote = "暂时无法读取 Windows 启动项";
            Message("暂时无法读取 Windows 启动项，请检查系统权限。");
        }
        Raise(nameof(Startup)); Raise(nameof(StartupAvailable)); Raise(nameof(StartupNote));
    }
    private ThemePalette theme = ThemePalette.For(ColorTheme.Jade);
    private ContrastColors? contrast;
    internal ThemePalette DisplayTheme { get; private set; } = ThemePalette.For(ColorTheme.Jade);
    internal event Action<ThemePalette>? DisplayThemeChanged;
    public bool HighContrast => contrast.HasValue;

    internal bool ApplyContrast(ContrastColors? colors)
    {
        if (contrast == colors) return false;
        contrast = colors;
        Raise(nameof(HighContrast));
        RefreshDisplayTheme();
        return true;
    }

    private void RefreshDisplayTheme()
    {
        DisplayTheme = contrast is { } colors ? new(theme, colors) : theme;
        DisplayThemeChanged?.Invoke(DisplayTheme);
    }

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
            RefreshDisplayTheme();
            ThemeChanged?.Invoke(theme);
        }
    }
    public bool CustomOrder { get; set; }
    public string SortLabel => CustomOrder ? "自定义顺序" : "电量优先";
    public string Heading => Manage ? "管理设备" : "我的外设";
    public string ManageLabel => Manage ? "返回面板" : "管理设备";
    private string summary = "尚未发现设备";
    private DeviceRow? lowest;
    public DeviceRow? Lowest => MonitoringPaused || !Grouped ? null : lowest;
    public bool HasLowest => Lowest != null;
    public string LowestHint => Lowest is { } row ? $"查看最低电量设备 · {row.Title} {row.Value}" : "";
    public bool MonitoringPaused { get; private set; }
    public string Summary => Searching ? $"{Rows.Count} / {all.Count} 台设备  ·  " +
        (MonitoringPaused ? "全部监控已暂停" : "含隐藏设备") :
        FindingUsb ? Rows.Count == 0 ? "仅列出查找期间新接入的 USB 外设" :
            $"找到 {Rows.Count} 项  ·  点击卡片核对连接方式" :
        MonitoringPaused ? $"已发现 {all.Count} 台  ·  全部监控已暂停" :
        Busy ? "正在检查设备连接…" : summary;
    public string PauseLabel => MonitoringPaused ? "恢复监控" : "暂停全部";
    public string PauseGlyph => MonitoringPaused ? "M3,1 L13,7 L3,13 Z" : "M2,1 H6 V13 H2 Z M9,1 H13 V13 H9 Z";
    public string Notice { get; private set; } = "";
    public bool HasNotice => Notice.Length > 0;
    private DateTimeOffset renderedAt;
    public bool ReadingPreferencesWritable { get; private set; } = true;
    public string AutomaticReadingHelp => "仅适用于已审核的接口。关闭后不影响常规读取和手动设为“始终”的连接。"
        + (ReadingPreferencesWritable ? "" : "设置只读，本次更改不会写入磁盘。");
    public bool ShowRememberReading => ReadingPreferencesWritable && Selected?.CanRememberReading == true;
    public IReadOnlyList<ReadingControls> BoundReadingControls =>
        Selected?.OtherReadingActions.Where(a => ReadingPreferencesWritable || !a.Intent.Remember)
            .GroupBy(a => a.Intent.Channel, StringComparer.Ordinal)
            .Select(g => new ReadingControls(g.First().Connection, g.First().Description, g.ToArray())).ToArray() ?? [];
    public string ReadingHint => Selected?.ReadingHint(ReadingPreferencesWritable) ?? "";
    public bool ShowReadingHint => ReadingHint.Length > 0;
    private void RaiseReadingOptions()
    {
        Raise(nameof(ShowRememberReading));
        Raise(nameof(BoundReadingControls));
        Raise(nameof(ReadingHint));
        Raise(nameof(ShowReadingHint));
    }
    private bool automaticReading = true;
    public bool AutomaticReading
    {
        get => automaticReading;
        set
        {
            if (automaticReading == value || BackupBusy) return;
            Requested?.Invoke(value ? "auto-reading-on" : "auto-reading-off", null);
        }
    }
    internal void SetAutomaticReading(bool enabled, bool writable)
    {
        if (ReadingPreferencesWritable != writable)
        {
            ReadingPreferencesWritable = writable;
            Raise(nameof(ReadingPreferencesWritable));
            Raise(nameof(AutomaticReadingHelp));
            RaiseReadingOptions();
        }
        automaticReading = enabled;
        Raise(nameof(AutomaticReading));
    }
    internal void SyncAutomaticReading(bool enabled)
    {
        if (enabled == AutomaticReading) return;
        // User changes and restores already update the switch synchronously.
        // The monitor may also stop trials if it runs out of space to save an opt-out.
        SetAutomaticReading(enabled, ReadingPreferencesWritable);
        if (!enabled) Message("读取设置已达上限，自动试读已关闭。可在设置中整理旧连接。");
    }
    public bool GamepadsEnabled { get; private set; }
    public bool GamepadToggle
    {
        get => GamepadsEnabled;
        set { if (value != GamepadsEnabled) Requested?.Invoke("gamepads", null); }
    }
    public void SetGamepads(bool enabled)
    {
        GamepadsEnabled = enabled;
        Raise(nameof(GamepadsEnabled)); Raise(nameof(GamepadToggle));
    }

    public bool InspectDevice
    {
        get;
        set
        {
            if (value == field) return;
            field = value;
            if (!value)
            {
                Comparing = false;
                IncludeHardware = false;
                SetDiagnostic("");
            }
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
        _ when Selected?.IndicatorGuide != null =>
            "无线模式下，短按 Fn + 1、2 或 3 切到与本机配对的蓝牙通道，等待读数。短按 Fn + 4 可切回 2.4G。请勿长按，以免进入配对模式。",
        DiagnosticProblem.NotFound => "先查看隐藏组和已绑定的连接。确认系统已识别设备，再唤醒外设并点重试。",
        DiagnosticProblem.Accuracy => "核对连接、对应电池和时间。关闭厂商工具后刷新，再分时与官方读数对照。",
        DiagnosticProblem.Disconnects => "分别记录睡眠、唤醒和重新插拔时的状态。接收器仍在不代表鼠标在线。",
        _ when Selected is { ShowUsbChecks: true, HasReading: false, Card.Active.Error: Failure.Unsupported } =>
            Selected.Card.Device.UsbProperty switch
            {
                UsbBatteryProperty.Conflicting or UsbBatteryProperty.Invalid =>
                    "重新插拔后点“重试”。如仍有异常，可勾选接口规格并生成诊断报告。",
                _ when Selected.Card.Device.Link == LinkKind.Receiver =>
                    "先确认外设已唤醒。接收器本身无法证明外设的连接状态或电量。",
                _ => "可以先用设备指示灯或厂商工具核对电量。如需反馈，请附上型号和接口规格。"
            },
        _ => Selected is { } row && !row.HasReading ? row.Explanation :
            "检查读数来源和最近成功时间。若使用网页驱动，请先关闭页面并恢复监控。"
    };
    public string DiagnosticPreview { get; private set; } = "";
    public bool PreviewVisible => DiagnosticPreview.Length > 0;
    public bool CompatibilityPreview { get; private set; }
    public bool GeneralDiagnostic => !CompatibilityPreview;

    public bool PreviewCurrentUsb(DeviceCard current, Version windows, Failure bluetooth,
        Failure usb, DateTimeOffset now)
    {
        if (!Details || Selected is not { ShowUsbChecks: true } row || !row.SameDiagnosticScope(current))
        {
            IncludeHardware = false;
            SetDiagnostic("");
            return false;
        }
        var text = DiagnosticReport.CurrentUsb(current, windows, bluetooth, usb, now,
            (DiagnosticProblem)ProblemIndex);
        InspectDevice = true;
        IncludeHardware = false;
        SetDiagnostic(text, currentUsb: true);
        return PreviewVisible;
    }

    public void SetPaused(bool paused)
    {
        if (MonitoringPaused == paused) return;
        MonitoringPaused = paused;
        if (paused) RefreshEarbudEstimates();
        UpdateHomeAssociation();
        RefreshCardEstimates();
        if (paused)
        {
            EndUsbSearch();
            lowest = null;
        }
        DrawHistory();
        Raise(nameof(MonitoringPaused)); Raise(nameof(Summary)); Raise(nameof(PauseLabel)); Raise(nameof(PauseGlyph));
        Raise(nameof(CanRefresh)); Raise(nameof(CanFindUsb)); Raise(nameof(Empty));
        RefreshListActions();
    }

    public void SetDiagnostic(string value, bool currentUsb = false)
    {
        DiagnosticPreview = value;
        CompatibilityPreview = currentUsb && value.Length > 0;
        Raise(nameof(CompatibilityPreview)); Raise(nameof(GeneralDiagnostic));
        Raise(nameof(DiagnosticPreview)); Raise(nameof(PreviewVisible));
    }

    public static string Version => AppVersion.Current;
    public UpdateViewModel Updates { get; }

    private void ChangeTaskbar(string id, bool enabled) => Requested?.Invoke(enabled ? "taskbar-on" : "taskbar-off", id);
    private void ChangeTaskbarColor(string id, int? color) => TaskbarColorChanged?.Invoke(id, color);

    public void Display(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, bool custom,
        IReadOnlyList<DeviceCard>? remembered = null, IReadOnlySet<string>? usbMatches = null)
    {
        if (CheckingConnection)
        {
            if (usbMatches != null) connectionMatches = usbMatches;
            else
            {
                EndConnectionCheck();
                Message("USB 设备列表暂不可用，核对已结束。");
            }
        }
        if (FindingUsb)
        {
            if (usbMatches != null) this.usbMatches = usbMatches;
            else
            {
                EndUsbSearch();
                Message("USB 设备列表暂不可用，已结束查找。刷新成功后可重新开始。");
            }
        }
        // Capture before DeviceRow.Update mutates the row that the minimum badge binds to.
        HomeHeader? previousHeader = Home && Grouped && !FindingUsb && !MonitoringPaused && Rows.Count != 0
            ? new(Summary, Lowest, Lowest?.Title, Lowest?.Percent) : null;
        bool sortChanged = CustomOrder != custom;
        var previousSelection = Selected;
        renderedAt = now;
        rememberedConnections = remembered ?? [];
        CustomOrder = custom;
        // Hardware details are opt-in for this exact set of interfaces only. A
        // mode switch or replacement must not reuse consent from a previous view.
        if (InspectDevice && (IncludeHardware || PreviewVisible || Comparing) && Selected is { } inspected &&
            (cards.FirstOrDefault(c => c.Id == inspected.Id) is not { } current || !inspected.SameDiagnosticScope(current)))
        {
            Comparing = false;
            IncludeHardware = false;
            SetDiagnostic("");
        }
        // Keep WPF item containers, focus and in-progress edits when only telemetry changes.
        bool refreshDetails = true;
        void UpdateRow(DeviceRow row, DeviceCard value)
        {
            bool rebind = row.Update(value, now, CardHistory);
            if (row == previousSelection) refreshDetails = rebind;
        }
        if (cards.Count == all.Count && all.Select(r => r.Id).SequenceEqual(cards.Select(c => c.Id)))
        {
            for (int i = 0; i < cards.Count; i++) UpdateRow(all[i], cards[i]);
        }
        else
        {
            var existing = all.ToDictionary(row => row.Id, StringComparer.Ordinal);
            var next = new List<DeviceRow>(cards.Count);
            foreach (var card in cards)
            {
                var row = existing.GetValueOrDefault(card.Id) ?? ResolvedConnectionRow(existing, card, cards);
                // An incomplete USB scan may already have shown a separate
                // receiver guard before the original bound group acquired this ID.
                if (card.CanSplit && IsReceiverGuard(row))
                    row = ResolvedConnectionRow(existing, card, cards) ?? row;
                if (card.CanSplit && row?.Card.CanSplit == true && Selected is { } guard && IsReceiverGuard(guard) &&
                    row.Card.BoundConnections.Any(mode => mode.Id == new ChannelKey(guard.Card.Device.BusId, LinkKind.Usb).Id) &&
                    card.Channels.Any(c => c.Device.Id == guard.Id && c.Device.Label != null))
                {
                    AdoptResolvedSettings(guard.Card.Options, card.Options);
                    Selected = row;
                }
                if (row != null) UpdateRow(row, card);
                else row = new DeviceRow(card, now, CardHistory)
                {
                    TaskbarRequested = ChangeTaskbar,
                    TaskbarColorRequested = ChangeTaskbarColor
                };
                next.Add(row);
            }
            all = next;
            if (Selected is { } old)
            {
                var same = all.FirstOrDefault(r => r.Id == old.Id);
                if (same == null && old.Card.Device is { ReceiverSlots: > 0, FixedReceiverRoles: false } && HasDraft)
                {
                    receiverDraft = new(old.Id, Alias, DriverUrl, Low, Critical, Order, Muted, ChargeTargetIndex);
                    Message("接收器配对已变化。修改仅为原设备暂存，未应用到新设备。");
                }
                Selected = same;
            }
        }
        RefreshEarbudEstimates();
        RefreshNotificationBlock();
        UpdateRows(previousHeader);
        if (sortChanged)
        {
            Raise(nameof(CustomOrder));
            Raise(nameof(SortLabel));
        }
        CheckEarbudSelection();
        // Home and settings have no live selection. Rebuilding the hidden bindings
        // on every monitor tick also wakes the history and connection editors.
        if (previousSelection == null && Selected == null) return;
        // A successful first trial changes the row ID. Stay in details for
        // this exact slot, loading only the newly confirmed owner's options.
        if (Selected == null && previousSelection?.Card is { NeedsReceiverIdentity: true, CanSplit: false } slot &&
            all.FirstOrDefault(r => r.Card.Device is { Key.Child: not null, ReceiverSlots: > 0 } e &&
                (e.Key with { Child = null }) == slot.Device.Key && r.Card.Active.PreviewEnabled) is { } identified &&
            receiverDraft?.Owner != slot.Id)
        {
            Open(identified.Id);
            Message("已确认配对设备，可在“显示”中绑定其他连接。");
            return;
        }
        UpdateConnections(refresh: true);
        DrawHistory();
        Raise(nameof(ChargeHint));
        // DeviceRow already sent the changed reading, age and reminder properties.
        // Replacing the whole selection here discards live per-connection buttons.
        if (!refreshDetails && previousSelection == Selected) return;
        Raise(nameof(CanOpenDriver));
        Raise(nameof(Troubleshooting));
        Raise(nameof(Selected));
        Raise(nameof(SelectedIcon));
        RaiseReadingOptions();
        if (previousSelection != Selected)
        {
            Raise(nameof(Home)); Raise(nameof(Details)); Raise(nameof(ShowSearchButton));
        }
    }

    public void Working(bool value)
    {
        if (Busy == value) return;
        Busy = value;
        Raise(nameof(CanFindUsb));
        Raise(nameof(Busy)); Raise(nameof(CanRefresh)); Raise(nameof(Empty)); Raise(nameof(Summary));
    }

    private readonly record struct HomeHeader(string Summary, DeviceRow? Minimum, string? Title, int? Percent);

    private void UpdateRows(HomeHeader? previousHeader = null)
    {
        var visible = VisibleRows();
        if (SettingsOpen)
        {
            var choices = all.Where(r => r.CanSelectTaskbar)
                .OrderByDescending(r => r.ShowOnTaskbar)
                .ThenBy(r => r.Card.Options.TaskbarRank ?? int.MaxValue).ThenBy(r => r.Card.Options.Order)
                .ThenBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Id, StringComparer.Ordinal).ToArray();
            int selectedCount = choices.Count(r => r.ShowOnTaskbar);
            for (int i = 0; i < choices.Length; i++)
                choices[i].SetTaskbarMoves(i > 0 && i < selectedCount, i < selectedCount - 1);
            if (!TaskbarChoices.SequenceEqual(choices))
            {
                TaskbarChoices = choices;
                Raise(nameof(TaskbarChoices));
            }
            Raise(nameof(TaskbarLabel)); Raise(nameof(TaskbarHint));
        }
        if (renaming != null && !all.Contains(renaming)) EndRename();
        UpdateHomeAssociation();
        // Keep the existing input control (including IME composition) during battery-driven reorders.
        if (!Rows.SequenceEqual(visible) &&
            (renaming == null || Rows.Count != visible.Length || !Rows.ToHashSet().SetEquals(visible)))
        {
            Rows = visible;
            Raise(nameof(Rows));
        }
        UpdateSections();
        // This shortcut follows the visible list, even when the user has pinned a different tray device.
        lowest = null;
        int connected = 0, low = 0, charging = 0;
        foreach (var row in Rows)
        {
            if (!row.Online) continue;
            connected++;
            if (row.IsLow) low++;
            else if (row.AnyCharging) charging++;
            if (row.Percent is not int level) continue;
            if (!MonitoringPaused && (lowest == null || level < lowest.Percent)) lowest = row;
        }
        summary = Manage ? $"共 {Rows.Count} 台  ·  含隐藏及暂未适配的设备" :
            Rows.Count == 0 && all.Count > 0 ? $"已发现 {all.Count} 台设备  ·  均在“隐藏”分组" :
            $"{Rows.Count} 台{(Rows.Count < all.Count ? "常用" : "")}设备  ·  {connected} 台已连接" +
            (low > 0 ? $"  ·  {low} 台低电量" : charging > 0 ? $"  ·  {charging} 台充电中" : "");
        if (previousHeader is { } previous && Rows.Count != 0)
        {
            if (previous.Summary != Summary) Raise(nameof(Summary));
            if (previous.Minimum != Lowest)
            {
                Raise(nameof(Lowest));
                Raise(nameof(HasLowest));
            }
            if (previous.Minimum != Lowest || previous.Percent != Lowest?.Percent || previous.Title != Lowest?.Title)
                Raise(nameof(LowestHint));
            return;
        }
        Raise(nameof(Summary)); Raise(nameof(Empty)); Raise(nameof(ShowPlaceholder));
        RefreshListActions();
    }

    private void RefreshListActions()
    {
        Raise(nameof(Lowest)); Raise(nameof(HasLowest)); Raise(nameof(LowestHint));
        Raise(nameof(ShowHiddenGuide)); Raise(nameof(HiddenGuide));
        Raise(nameof(ShowDiscoveryActions));
        Raise(nameof(EmptyTitle)); Raise(nameof(EmptyHint)); Raise(nameof(EmptyAction)); Raise(nameof(EmptyCommand));
    }

    public void Message(string message)
    {
        if (PendingHide.HasValue)
        {
            PendingHide = null;
            Raise(nameof(CanUndoHide));
        }
        ClearRejection();
        Notice = message;
        Raise(nameof(Notice)); Raise(nameof(HasNotice));
    }

    public void Open(string id, bool editDriver = false, bool connections = false)
    {
        if (!CanLeaveRename() || all.FirstOrDefault(r => r.Id == id) is not { } selected) return;
        EndUsbSearch();
        Updates.CancelManualCheck();
        CancelRename();
        TaskbarEditor.Finish(false);
        MergeId = null;
        Selected = selected;
        ClearHomeAssociation();
        CheckEarbudSelection();
        RefreshNotificationBlock();
        comparing = false;
        Timeline = [];
        parked = null;
        Chart = null;
        InspectDevice = IncludeHardware = false;
        ProblemIndex = 1;
        SetDiagnostic("");
        SettingsOpen = false;
        FocusTaskbar = FocusDiagnostics = false;
        ResetBackup();
        var settings = selected.Card.Options;
        Alias = settings.Alias ?? "";
        FocusDriver = editDriver;
        FocusConnections = connections;
        DriverUrl = settings.DriverUrl ?? "";
        Low = settings.Low.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Critical = settings.Critical.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Order = settings.Order.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Muted = settings.Muted;
        ChargeTargetIndex = settings.ChargeTarget switch { 80 => 1, 90 => 2, 100 => 3, _ => 0 };
        UpdateConnections();
        DrawHistory();
        Message("");
        RestoreReceiverDraft(selected);
        RaiseAll();
    }

    private bool CanLeaveRename()
    {
        if (!HasRenameDraft) return true;
        Message(FinishRename);
        return false;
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
        renameSection = null;
        if (row != null) row.Rename = null;
        Raise(nameof(ShowSearchButton));
        Raise(nameof(CanFindUsb));
        if (Notice is InvalidAlias or FinishRename or RenameConflict) Message("");
    }

    internal bool CommitRename(string id, DeviceCard? current, Func<string, DeviceSettings, bool> save)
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
        if (draft.OriginalAlias != current.Options.Alias || !save(id, updated))
        {
            Message(RenameConflict);
            return false;
        }
        CancelRename();
        return true;
    }

    public void Navigate(bool settings = false, bool? manage = null, bool focusUpdates = false)
    {
        if (!CanLeaveRename()) return;
        EndUsbSearch();
        TaskbarEditor.Finish(false);
        if (!settings) Updates.CancelManualCheck();
        CancelRename();
        Selected = null;
        CloseEarbudPreview();
        UpdateConnections();
        FocusDriver = false;
        FocusConnections = false;
        DriverUrl = "";
        parked = null;
        Chart = null;
        comparing = false;
        Timeline = [];
        HistoryParts = [];
        HistoryConnections = [];
        InspectDevice = IncludeHardware = false;
        SetDiagnostic("");
        SettingsOpen = settings;
        // A reminder template is a panel-level draft. Navigating away must
        // neither apply it to newly seen devices nor silently reset the inputs.
        SetTestResult(null);
        ResetBackup();
        FocusUpdates = settings && focusUpdates;
        FocusTaskbar = FocusDiagnostics = false;
        if (settings || manage.HasValue) ResetSearch();
        Manage = manage ?? Manage;
        Message("");
        UpdateRows();
        RaiseAll();
    }

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void RaiseAll() => Raise(string.Empty);
}
