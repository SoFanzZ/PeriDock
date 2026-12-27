using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Application.Updates;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop;

public partial class App
{
    private void ExpireBinding(object? sender = null, EventArgs? args = null)
    {
        bindingExpiry.Stop();
        monitor.ForgetBindingUndo();
        model.OfferUndo(null);
    }

    private async Task<bool> ConfirmReadingAsync()
    {
        if (writer == null)
        {
            model.Message("设置只读，读取选择仅在本次运行有效。");
            return false;
        }
        bool saved = await writer.ConfirmPendingAsync();
        if (stopping) return false;
        if (!saved) model.Message("本次更改已生效，但读取设置未写入。请检查目录权限。");
        return saved;
    }

    private async void HandlePreview(PreviewIntent intent)
    {
        if (stopping) return;
        try
        {
            if (intent.Enable && (gate.Paused || !platform.Discovery.HidWatchReady))
            {
                model.Message("请先恢复监控，等待 USB 监听就绪。");
                return;
            }
            if (intent.Remember && writer == null)
            {
                model.Message("设置只读，无法记住选择。可仅在本次连接中启用。");
                return;
            }
            var original = model.Selected?.Card.Channels.FirstOrDefault(c => c.Device.Id == intent.Channel);
            var group = monitor.ApplyPreview(intent);
            if (group == null)
            {
                DisplayPanel(monitor.Capture());
                model.Message("设备连接或试读状态已变化，请重新确认。");
                return;
            }
            // Promoting an already running session must not force another device read.
            bool upgrade = intent.Remember && original?.PreviewEnabled == true;
            bool persistent = intent.Remember || !intent.Enable &&
                original?.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered;
            if (intent.Enable && !upgrade)
                await RefreshAsync(true, group, channel: intent.Slot == 0 ? intent.Channel : null);
            if (!persistent)
            {
                if (!intent.Enable) model.Message("已停止这条连接的本次试读或监听。");
                return;
            }
            // Another click, a safety stop or an inventory change may have superseded
            // this selection while the settings writer was coalescing changes.
            if (stopping || !await ConfirmReadingAsync() || model.Selected?.Id != group ||
                monitor.Settings.ReadingChoices.GetValueOrDefault(intent.Channel)?.Enabled != intent.Enable) return;
            if (upgrade) model.Message("已记住这条连接的读取方式。");
            else if (!intent.Enable) model.Message("已停用这条连接的自动读取，重新连接后仍保持关闭。");
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Shell, DeviceErrors.From(ex));
            model.Message("试读状态未能更新，请重新核对设备。");
        }
    }

    private async void HandleInspection(InspectionIntent intent)
    {
        bool Visible() => !stopping && !smoke && !gate.Paused && panel?.IsVisible == true &&
            model.Selected is { } row && intent.Matches(row.Card);
        bool StillCurrent() => Visible() && monitor.Snapshot().Any(intent.Matches);
        try
        {
            if (!Visible()) return;
            var card = monitor.Snapshot().FirstOrDefault(intent.Matches);
            if (card == null)
            {
                model.Message("连接已变化，请重新选择设备。");
                return;
            }
            if (intent.Kind == InspectionKind.NearbyEarbuds)
            {
                await model.InspectEarbudsAsync(card, platform.Earbuds.InspectAsync, StillCurrent);
                return;
            }
            if (intent.Kind != InspectionKind.Firmware) return;
            var status = await monitor.ReadFeaturesAsync(intent.Channel);
            if (StillCurrent()) model.Message(status switch
            {
                Failure.None => "已更新设备信息。",
                Failure.Unsupported => "该通道没有公开可读的固件版本。",
                _ => "固件信息读取失败，" + DeviceRow.FailureText(status) + "。"
            });
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Shell, DeviceErrors.From(ex));
            if (!stopping) model.Message("未能读取设备信息，请稍后重试。");
        }
    }

    private async void Handle(string action, string? id)
    {
        if (stopping) return;
        try
        {
            switch (action)
            {
                case "exit": await StopAsync(); return;
                case "glance":
                    if (registration != null && registration.Active != GlanceShortcut.Disabled) DisplayGlance();
                    return;
                case "glance-preview":
                    if (gate.Paused) model.Message("监控已暂停，恢复后再查看电量。");
                    else DisplayGlance();
                    return;
                case "open": Reveal(); return;
                case "toggle":
                    if (panel?.IsVisible == true) panel.Dismiss();
                    else if (panel == null || panel.CanReopen)
                        Reveal();
                    return;
                case "hide": panel?.Dismiss(); return;
                case "notice-click":
                    Reveal();
                    if (!model.CanLeaveDetails()) return;
                    var fresh = monitor.Capture();
                    DisplayPanel(fresh);
                    if (id != null && fresh.Cards.Any(c => c.Id == id)) model.Open(id);
                    else model.Navigate(manage: false);
                    return;
                case "test-reminder":
                    if (!model.SettingsOpen) return;
                    var block = WindowsIntegration.GetNotificationBlock();
                    model.SetTestResult(block == NotificationBlock.None && !gate.Paused && tray?.TestReminder() == true, block);
                    return;
                case "apply-reminders":
                    if (!model.SettingsOpen || model.ReadTemplate() is not { } template) return;
                    if (!monitor.TrySetReminderTemplate(template))
                    {
                        model.Message("现有设备太多，无法保留所有阈值。请先整理旧连接。");
                        return;
                    }
                    if (model.CanUndoBinding) ExpireBinding();
                    model.SetReminderDefaults(template);
                    model.Message(writer == null ? "设置只读，新设备阈值仅本次运行有效。" : "已应用新设备阈值，保留现有设备设置。");
                    return;
                case "device":
                    Reveal();
                    if (id != null && model.CanLeaveDetails()) model.Open(id);
                    return;
                case "detach":
                    if (id == null || model.Selected == null || !model.CanLeaveDetails()) return;
                    if (!monitor.TryDetach(model.Selected.Card, id))
                    {
                        DisplayPanel(monitor.Capture());
                        model.Message("连接已变化，请确认后重试。");
                        return;
                    }
                    ExpireBinding();
                    DisplayPanel(monitor.Capture());
                    model.Navigate(manage: true);
                    string detached = writer == null ? "设置只读，解绑仅在本次运行有效。" : "已解除这条连接，其他连接仍绑定在一起。";
                    model.Message(detached);
                    await RefreshAsync(success: detached);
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
                    if (gate.Paused) model.Message("已取消让出接口。全局监控仍处于暂停状态。");
                    else await RefreshAsync(true, selected, restoredBus: released.Device.BusId);
                    return;
                case "diagnostic-settings":
                case "taskbar-settings":
                    if (action == "diagnostic-settings" ? model.OpenDiagnosticSettings() : model.OpenTaskbarSettings())
                        model.ReadStartup(WindowsIntegration.AutoStartEnabled, WindowsIntegration.OtherStartupPath);
                    Reveal();
                    return;
                case "settings":
                case "update-settings":
                    if (!model.CanLeaveDetails()) { Reveal(); return; }
                    model.Navigate(settings: true, focusUpdates: action == "update-settings");
                    model.ReadStartup(WindowsIntegration.AutoStartEnabled, WindowsIntegration.OtherStartupPath);
                    Reveal();
                    return;
                case "startup-update":
                    await model.Updates.CheckAsync(Releases, manual: false, StartupNetwork.WaitAsync);
                    return;
                case "update-source": SwitchSource(); return;
                case "check-updates":
                    await model.Updates.CheckAsync(Releases, manual: true);
                    return;
                case "auto-updates":
                    monitor.DesktopSettings.SetUpdateChecks(model.Updates.CheckOnStartup);
                    if (writer == null) model.Message("设置文件只读，当前修改仅在本次运行有效。");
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
                case "auto-reading-on" or "auto-reading-off":
                    if (model.BackupBusy) return;
                    bool automatic = action == "auto-reading-on";
                    monitor.SetAutomaticReading(automatic);
                    model.SetAutomaticReading(automatic, writer != null);
                    await ConfirmReadingAsync();
                    if (!stopping && automatic && model.AutomaticReading && !gate.Paused && platform.Discovery.HidWatchReady)
                        await RefreshAsync();
                    return;
                case "gamepads":
                    bool useGamepads = !model.GamepadsEnabled;
                    monitor.SetGamepadsEnabled(useGamepads);
                    model.SetGamepads(useGamepads);
                    if (useGamepads && !gate.Paused) await RefreshAsync();
                    if (writer == null) model.Message("设置文件只读，当前修改仅在本次运行有效。");
                    return;
                case "history":
                    await ConfigureHistoryAsync(!model.HistoryEnabled, monitor.Settings.HistoryDays);
                    return;
                case "history-cleanup": await RemoveHistoryFileAsync(retry: true); return;
                case "retain-day" or "retain-week" or "retain-month":
                    int days = action switch { "retain-day" => 1, "retain-week" => 7, _ => 30 };
                    if (model.HistoryEnabled && model.RetentionDays != days) await ConfigureHistoryAsync(true, days);
                    return;
                case "history-pause": ToggleHistoryPause(); return;
                case "history-csv": await ExportHistoryAsync(); return;
                case "backup-export" or "backup-read" or "backup-apply": await BackupAsync(action); return;
                case "old-list" or "old-remove": await MaintainConnectionsAsync(action); return;
                case "point-create" or "point-read" or "point-before" or "point-confirm":
                    await RestorePointAsync(action); return;
                case "point-cancel": model.DismissPoint(); model.Message(""); return;
                case "backup-cancel": model.RestorePreview = null; model.Message(""); return;
                case "diagnostic":
                    model.SetDiagnostic(DiagnosticReport.Create(monitor.Snapshot(),
                        Environment.OSVersion.Version, monitor.BluetoothError,
                        monitor.UsbError, DateTimeOffset.UtcNow,
                        gamepadError: model.GamepadsEnabled ? monitor.GamepadError : null));
                    return;
                case "clear-preview": model.SetDiagnostic(""); return;
                case "export": await ExportAsync(); return;
                case "startup-on":
                case "startup-off":
                    bool enabled = action == "startup-on";
                    try { WindowsIntegration.SetAutoStart(enabled); }
                    finally { model.ReadStartup(WindowsIntegration.AutoStartEnabled, WindowsIntegration.OtherStartupPath); }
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
                case "clear-search": panel?.ClearSearch(); return;
                case "check-connections": model.ToggleConnectionCheck(); return;
                case "keep-binding": ExpireBinding(); return;
                case "undo-binding":
                    if (model.LastBoundId is not { } owner || !model.CanLeaveDetails()) return;
                    if (!monitor.TryUndoBinding(out var review, model.BindingConfirmation))
                    {
                        if (review != null) model.OfferUndo(owner, review);
                        else
                        {
                            ExpireBinding();
                            model.Message("撤销已过期或连接已变化。可在“显示”中检查绑定。");
                        }
                        return;
                    }
                    ExpireBinding();
                    if (model.Selected?.Id == owner) model.Navigate(manage: true);
                    DisplayPanel(monitor.Capture());
                    model.Message("已恢复原连接和设置，电量等待重新读取。");
                    await RefreshAsync();
                    return;
                case "undo-hide":
                    if (model.PendingHide is not { } lastHidden) return;
                    model.Message(monitor.TrySetHidden(lastHidden.Id, false, lastHidden.Pinned)
                        ? "" : "设备状态已变化，可在“管理设备”中查看。");
                    return;
                case "sort":
                    monitor.DesktopSettings.SetOrder(monitor.Settings.Sort == ListOrder.Custom ? ListOrder.Battery : ListOrder.Custom);
                    return;
                case "bluetooth": WindowsIntegration.OpenOfficial(Vendor.Other); return;
                case "notification-settings": WindowsIntegration.OpenNotificationSettings(); return;
                case "compatibility-guide":
                    if (!ProductLinks.OpenCompatibilityGuide())
                        model.Message("未找到兼容性目录，请完整解压软件包。源码用户可查阅 docs/hid-catalog.md。");
                    return;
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
            var driverChannel = action == "driver-interface" ? id : null;
            if (action == "driver-interface")
            {
                if (driverChannel == null) return;
                id = model.Selected?.Id;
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
                case "history-clear": await ClearHistoryAsync(card); return;
                case "copy-comparison":
                    if (model.VerifiedComparison(card) is not { } comparison)
                    {
                        model.Comparing = false;
                        model.Message("连接已变化或对照未填写，请重新核对。");
                        return;
                    }
                    System.Windows.Clipboard.SetText(comparison);
                    model.Message("已复制手工对照，不含诊断报告。");
                    return;
                case "compatibility":
                    if (!model.PreviewCurrentUsb(card, Environment.OSVersion.Version,
                        monitor.BluetoothError, monitor.UsbError, DateTimeOffset.UtcNow))
                        model.Message("当前连接已变化，请核对后重新预览。");
                    return;
                case "copy-report" or "open-feedback":
                    if (!model.InspectDevice || !model.PreviewVisible || model.Selected?.SameDiagnosticScope(card) != true)
                    {
                        model.SetDiagnostic("");
                        model.Message("请重新预览当前设备的报告。");
                        return;
                    }
                    if (action == "open-feedback") WindowsIntegration.OpenDriver(DiagnosticReport.FeedbackUrl);
                    else
                    {
                        System.Windows.Clipboard.SetText(model.DiagnosticPreview);
                        model.Message("已复制预览中的报告。请检查后再分享。");
                    }
                    return;
                case "device-diagnostic":
                    if (model.Selected?.Id != card.Id || !model.InspectDevice) return;
                    if (model.IncludeHardware && (!model.Selected.HasUsbMetadata || !model.Selected.SameDiagnosticScope(card)))
                    {
                        model.IncludeHardware = false;
                        model.Message("设备连接有变化。请核对设备后重新生成报告。");
                        return;
                    }
                    model.SetDiagnostic(DiagnosticReport.Create([card], Environment.OSVersion.Version,
                        monitor.BluetoothError, monitor.UsbError, DateTimeOffset.UtcNow,
                        (DiagnosticProblem)model.ProblemIndex, model.IncludeHardware,
                        model.GamepadsEnabled ? monitor.GamepadError : null));
                    return;
                case "save":
                    if (!model.HasDraft || !model.TryEdit(card.Options, out var changed)) return;
                    monitor.Configure(id, changed);
                    model.Navigate();
                    if (writer == null) model.Message("设置文件只读，当前修改仅在本次运行有效。");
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
                    if (!monitor.TrySetHidden(id, !card.Options.Hidden))
                    {
                        model.Message("设备列表已变化或设置已满，未修改隐藏状态。");
                        return;
                    }
                    if (!card.Options.Hidden && card.PanelGroup != PanelGroup.Hidden) model.HiddenNotice(card);
                    else model.Message("");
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
                case "quiet-discharge":
                case "resume-discharge":
                    bool quiet = action == "quiet-discharge";
                    model.Message(!monitor.TryQuietDischarge(id, quiet)
                        ? "状态已改变，请核对本设备的新读数。"
                        : quiet ? "本轮不再弹出低电和紧急提醒。" :
                        card.Options.Muted ? "已取消本轮静音。此设备仍为长期静音。" :
                        card.Options.SnoozeUntil > DateTimeOffset.UtcNow ? "已取消本轮静音，稍后提醒仍生效。" : "已取消本轮静音。");
                    return;
                case "snooze":
                    monitor.Snooze(id, TimeSpan.FromHours(1));
                    model.Message("此设备的提醒已延后 1 小时。");
                    return;
                case "resume-alerts":
                    if (card.Options.SnoozeUntil == null) return;
                    monitor.Configure(id, card.Options with { SnoozeUntil = null });
                    model.Message(card.Options.Muted ? "已取消延后。此设备仍处于静音状态。" : "已取消延后提醒。");
                    return;
                case "dismiss-association":
                    if (model.SuggestedPeer is not { } peer || !monitor.DismissAssociation(id, peer))
                    {
                        DisplayPanel(monitor.Capture());
                        model.Message("连接已变化，请重新核对。");
                        return;
                    }
                    model.ClearSuggestion();
                    if (writer == null) model.Message("设置只读，本次运行不再提示此组合。");
                    return;
                case "merge":
                    if (model.PrepareBinding(card) is not { } binding) return;
                    if (!monitor.TryMerge(binding))
                    {
                        DisplayPanel(monitor.Capture());
                        model.Message("连接已变化，请重新选择要绑定的设备。");
                        return;
                    }
                    DisplayPanel(monitor.Capture());
                    model.Open(binding.Primary, connections: true);
                    bindingExpiry.Stop();
                    bindingExpiry.Start();
                    model.OfferUndo(binding.Primary);
                    if (writer == null) model.Message("设置只读，绑定仅在本次运行有效。");
                    await RefreshAsync(true, binding.Primary, "");
                    return;
                case "split":
                    if (!model.CanLeaveDetails()) return;
                    if (model.Selected?.Card is not { } shown || shown.Id != id || !monitor.TrySplit(shown))
                    {
                        DisplayPanel(monitor.Capture());
                        model.Message("绑定的连接已变化，请核对后再解除。");
                        return;
                    }
                    ExpireBinding();
                    model.Navigate(manage: true);
                    await RefreshAsync();
                    return;
                case "driver":
                case "driver-interface":
                    if (!model.DriverCommandCurrent(card))
                    {
                        model.Message("设备连接已变化，请重新确认。");
                        return;
                    }
                    var custom = model.Selected?.Id == id ? model.CustomDriver : card.Options.DriverUrl;
                    var address = custom ?? WindowsIntegration.DefaultDriverUrl(card.Device.Vendor);
                    if (address == null) { model.Open(id, editDriver: true); return; }
                    var notice = await drivers.OpenAsync(card, address, () => !stopping, driverChannel,
                        target => monitor.Snapshot().FirstOrDefault(x => x.Id == card.Id)?.Channels.Any(c =>
                            Shell.DriverLauncher.StillHeld(c, target)) == true);
                    if (!stopping && (model.Home || model.Selected?.Id == id)) model.Message(notice);
                    return;
                case "official":
                    // This action is restricted to support articles or Bluetooth settings.
                    if (WindowsIntegration.DefaultDriverUrl(card.Device.Vendor) == null)
                        WindowsIntegration.OpenOfficial(card.Device.Vendor);
                    return;
            }
        }
        catch (DeviceCapacityException)
        {
            model.RejectCapacity(id);
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Shell, DeviceErrors.From(ex));
            model.Message("操作未完成，请检查系统权限或稍后重试。");
        }
    }

    private async Task SetPauseAsync(PauseCause cause, bool active)
    {
        if (active && model.CanUndoBinding) ExpireBinding();
        var transition = gate.Set(cause, active);
        model.SetPaused(gate.Manual);
        if (!transition) return;
        if (gate.Paused)
        {
            model.CloseEarbudPreview();
            glance?.Dismiss();
            model.TaskbarEditor.Finish(false);
            rescan.Stop();
            receiverCheck.Stop();
            UpdateWakeWindow();
            confirmation.Stop();
            monitor.Suspend(cause);
            platform.Discovery.StopWatching();
            return;
        }
        MaintainDiscovery(start: true);
        await monitor.ResumeAsync();
        nextScan = new(TimeProvider.System, TimeSpan.FromMinutes(1));
    }
}
