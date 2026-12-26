using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Application.Updates;
using PeriDock.Core;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop;

public partial class App
{
    private async void Handle(string action, string? id)
    {
        if (stopping) return;
        try
        {
            switch (action)
            {
                case "exit": await StopAsync(); return;
                case "open": Reveal(); return;
                case "toggle":
                    if (panel?.IsVisible == true) panel.Dismiss();
                    else if (panel == null || panel.CanReopen)
                        Reveal();
                    return;
                case "hide": panel?.Dismiss(); return;
                case "device":
                    Reveal();
                    if (id != null && model.CanLeaveDetails()) model.Open(id);
                    return;
                case "restore-card":
                case "restore-interface":
                    var selected = action == "restore-card" ? id : model.Selected?.Id;
                    var releasedChannels = monitor.Snapshot().FirstOrDefault(x => x.Id == selected)?.Channels
                        .Where(c => c.BusReleased && (action == "restore-card" || c.Device.Id == id))
                        .DistinctBy(c => c.Device.BusId).ToArray();
                    var released = releasedChannels is [var channel] ? channel : null;
                    if (released == null) return;
                    monitor.RestoreBus(released.Device.BusId);
                    await RefreshAsync(true, selected);
                    if (!stopping)
                    {
                        var affected = monitor.Snapshot().SelectMany(x => x.Channels)
                            .Where(c => c.Device.BusId == released.Device.BusId && !c.Paused).ToArray();
                        model.Message(affected.Any(c => c.Error == Failure.Busy) ? "接口仍被占用，请先关闭网页驱动。" :
                            affected.Length == 0 ? "已收回接口。单独暂停的设备保持暂停。" :
                            affected.Length > 1 ? $"已恢复共用此接口的 {affected.Length} 条连接。" : "已收回接口，监控已恢复。");
                    }
                    return;
                case "settings":
                case "update-settings":
                    if (!model.CanLeaveDetails()) { Reveal(); return; }
                    model.Navigate(settings: true, focusUpdates: action == "update-settings");
                    model.ReadStartup(WindowsIntegration.AutoStartEnabled);
                    Reveal();
                    return;
                case "startup-update":
                    await model.Updates.CheckAsync(Releases, manual: false);
                    return;
                case "update-source": SwitchSource(); return;
                case "check-updates":
                    await model.Updates.CheckAsync(Releases, manual: true);
                    return;
                case "auto-updates":
                    monitor.SetUpdateChecks(model.Updates.CheckOnStartup);
                    if (writer == null) model.Message("设置文件只读，当前修改仅在本次运行有效。");
                    if (!model.Updates.CheckOnStartup) model.Updates.CancelStartupCheck();
                    return;
                case "download-update":
                    await model.Updates.DownloadAsync(new UpdateDownloader(updateHttp, Releases),
                        System.IO.Path.Combine(home, "Updates"));
                    return;
                case "cancel-update": model.Updates.Cancel(); return;
                case "open-update": await ShowUpdateFolderAsync(); return;
                case "exit-update":
                    if (await ShowUpdateFolderAsync()) await StopAsync();
                    return;
                case "history":
                    ConfigureHistory(!model.HistoryEnabled, monitor.Settings.HistoryDays);
                    return;
                case "retain-day" or "retain-week" or "retain-month":
                    int days = action switch { "retain-day" => 1, "retain-week" => 7, _ => 30 };
                    if (model.HistoryEnabled && model.RetentionDays != days) ConfigureHistory(true, days);
                    return;
                case "history-pause": ToggleHistoryPause(); return;
                case "history-csv": await ExportHistoryAsync(); return;
                case "backup-export" or "backup-read" or "backup-apply": await BackupAsync(action); return;
                case "backup-cancel": model.RestorePreview = null; model.Message(""); return;
                case "diagnostic":
                    model.SetDiagnostic(DiagnosticReport.Create(monitor.Snapshot(),
                        Environment.OSVersion.Version, monitor.BluetoothError,
                        monitor.UsbError, DateTimeOffset.UtcNow));
                    return;
                case "clear-preview": model.SetDiagnostic(""); return;
                case "export": await ExportAsync(); return;
                case "startup-on":
                case "startup-off":
                    bool enabled = action == "startup-on";
                    try { WindowsIntegration.SetAutoStart(enabled); }
                    finally { model.ReadStartup(WindowsIntegration.AutoStartEnabled); }
                    if (model.StartupAvailable)
                        model.Message(model.Startup != enabled ? "未能更新 Windows 启动项，请检查系统设置。" :
                            enabled ? "下次登录 Windows 时将在托盘启动。" : "已关闭开机自启。");
                    return;
                case "back": if (model.CanLeaveDetails()) model.Navigate(); return;
                case "discard": model.Navigate(); return;
                case "all":
                    if (model.CanLeaveDetails()) model.Navigate(manage: true);
                    if (panel?.IsActive != true) Reveal();
                    return;
                case "manage": model.Navigate(manage: !model.Manage); return;
                case "sort":
                    monitor.SetOrder(monitor.Settings.Sort == ListOrder.Custom ? ListOrder.Battery : ListOrder.Custom);
                    return;
                case "bluetooth": WindowsIntegration.OpenOfficial(Vendor.Other); return;
                case "notification-settings": WindowsIntegration.OpenNotificationSettings(); return;
                case "guide":
                    if (!ProductLinks.OpenGuide())
                        model.Message("找不到随包手册，请重新解压完整程序包。源码用户可查看 docs/portable.md。");
                    return;
                case "releases": ShowRelease(); return;
                case "data-folder":
                    if (!ProductLinks.OpenDataFolder())
                        model.Message("本机数据目录尚未创建或无法访问。");
                    return;
                case "refresh":
                    if (gate.Paused) model.Message("请先恢复全部监控。");
                    else if (refreshes == 0) await RefreshAsync(true);
                    return;
                case "pause-all":
                    await SetPauseAsync(PauseCause.User, !gate.Manual);
                    model.Message("");
                    return;
                case "sleep": case "wake":
                    await SetPauseAsync(PauseCause.Sleep, action == "sleep");
                    return;
                case "lock": case "unlock":
                    await SetPauseAsync(PauseCause.ScreenLock, action == "lock");
                    return;
            }
            if (id == null) return;
            var card = monitor.Snapshot().FirstOrDefault(x => x.Id == id);
            if (action == "rename")
            {
                if (model.CommitRename(id, card, monitor.Configure) && writer == null)
                    model.Message("设置文件只读，当前修改仅在本次运行有效。");
                return;
            }
            if (card == null) return;
            switch (action)
            {
                case "history-clear": ClearHistory(card); return;
                case "device-diagnostic":
                    if (model.Selected?.Id != card.Id || !model.InspectDevice) return;
                    model.SetDiagnostic(DiagnosticReport.Create([card], Environment.OSVersion.Version,
                        monitor.BluetoothError, monitor.UsbError, DateTimeOffset.UtcNow,
                        (DiagnosticProblem)model.ProblemIndex, model.IncludeHardware));
                    return;
                case "save":
                    if (!model.TryEdit(card.Options, out var changed)) return;
                    monitor.Configure(id, changed);
                    model.Navigate();
                    if (writer == null) model.Message("设置文件只读，当前修改仅在本次运行有效。");
                    return;
                case "preview":
                    if (!card.Active.PreviewEnabled && (gate.Paused || card.Paused))
                    {
                        model.Message("请先恢复监控，再启用本次连接的试验协议。");
                        return;
                    }
                    if (!card.Active.PreviewEnabled && !platform.Discovery.HidWatchReady)
                    {
                        model.Message("暂时无法确认 USB 插拔状态。请等待系统监听恢复后再启用试验协议。");
                        return;
                    }
                    monitor.SetPreview(card.Device.Id, !card.Active.PreviewEnabled);
                    if (!card.Active.PreviewEnabled) await RefreshAsync(true, id);
                    return;
                case "firmware":
                    var status = await monitor.ReadFeaturesAsync(card.Device.Id);
                    if (model.Selected?.Id == id) model.Message(status switch
                    {
                        Failure.None => "已更新设备信息。",
                        Failure.Unsupported => "该通道没有公开可读的固件版本。",
                        _ => "固件信息读取失败，" + ViewModels.DeviceRow.FailureText(status) + "。"
                    });
                    return;
                case "retry":
                    if (card.Active.BusReleased) model.Message("请先关闭官方工具并恢复这个接口。");
                    else if (card.Paused) model.Message("请先恢复监控。");
                    else await RefreshAsync(true, id);
                    return;
                case "pause":
                    monitor.Configure(id, card.Options with { Paused = !card.Options.Paused });
                    if (card.Options.Paused) await RefreshAsync(true, id);
                    return;
                case "visibility":
                    monitor.Configure(id, card.Options with { Hidden = !card.Options.Hidden });
                    if (!card.Options.Hidden && card.Pinned) monitor.Pin(null);
                    return;
                case "taskbar-earlier":
                case "taskbar-later":
                    if (monitor.MoveTaskbarDevice(id, action == "taskbar-later" ? 1 : -1) && writer == null)
                        model.Message("设置只读，任务栏排序仅在本次运行有效。");
                    return;
                case "taskbar-on":
                case "taskbar-off":
                    monitor.Configure(id, card.Options with { ShowOnTaskbar = action == "taskbar-on" });
                    if (writer == null) model.Message("设置文件只读，当前修改仅在本次运行有效。");
                    return;
                case "pin":
                    if (card.Options.Hidden) monitor.Configure(id, card.Options with { Hidden = false });
                    monitor.Pin(card.Pinned ? null : id);
                    return;
                case "snooze":
                    monitor.Snooze(id, TimeSpan.FromHours(1));
                    model.Message("此设备的提醒已延后 1 小时。");
                    return;
                case "select-suggestion": model.SelectSuggestion(); return;
                case "merge":
                    if (model.MergeId is null) { model.Message("请先选择确认属于同一台设备的连接。"); return; }
                    if (!model.TryEdit(card.Options, out var keep)) return;
                    monitor.Configure(id, keep);
                    monitor.Merge(id, model.MergeId);
                    model.Navigate();
                    await RefreshAsync(true, id);
                    return;
                case "split":
                    if (!model.CanLeaveDetails()) return;
                    monitor.Split(id);
                    model.Navigate(manage: true);
                    await RefreshAsync();
                    return;
                case "driver":
                    var custom = model.Selected?.Id == id ? model.CustomDriver : card.Options.DriverUrl;
                    var address = custom ?? WindowsIntegration.DefaultDriverUrl(card.Device.Vendor);
                    if (address == null) { model.Open(id, editDriver: true); return; }
                    var notice = await drivers.OpenAsync(card, address, () => !stopping);
                    if (!stopping && (model.Home || model.Selected?.Id == id)) model.Message(notice);
                    return;
                case "official":
                    if (!card.Device.IsBluetooth && card.Device.Vendor != Vendor.Other)
                    {
                        if (!await monitor.ReleaseBusAsync(card.Device.BusId))
                        {
                            model.Message("接口尚未释放，暂未打开官方工具。请稍后重试。");
                            return;
                        }
                        model.Message("已让出本接口。关闭官方工具后可在详情中恢复该接口。");
                    }
                    WindowsIntegration.OpenOfficial(card.Device.Vendor);
                    return;
            }
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Shell, DeviceErrors.From(ex));
            model.Message("操作未完成，请检查系统权限或稍后重试。");
        }
    }

    private async Task SetPauseAsync(PauseCause cause, bool active)
    {
        var transition = gate.Set(cause, active);
        model.SetPaused(gate.Manual);
        if (!transition) return;
        if (gate.Paused)
        {
            model.TaskbarEditor.Finish(false);
            rescan.Stop();
            monitor.Suspend();
            platform.Discovery.StopWatching();
            return;
        }
        MaintainDiscovery(start: true);
        await monitor.ResumeAsync();
        nextScan = new(TimeProvider.System, TimeSpan.FromMinutes(1));
    }
}
