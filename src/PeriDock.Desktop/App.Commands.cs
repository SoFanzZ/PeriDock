using PeriDock.Application;
using PeriDock.Application.Storage;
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
                    else if (panel == null || DateTimeOffset.UtcNow - panel.LastHidden > TimeSpan.FromMilliseconds(300))
                        Reveal();
                    return;
                case "hide": panel?.Dismiss(); return;
                case "device":
                    if (id != null) model.Open(id);
                    Reveal();
                    return;
                case "settings":
                    model.Startup = WindowsIntegration.AutoStartEnabled();
                    model.Navigate(settings: true);
                    Reveal();
                    return;
                case "startup":
                    WindowsIntegration.SetAutoStart(model.Startup);
                    model.Message(model.Startup ? "下次登录后将在托盘启动。" : "已关闭登录启动。");
                    return;
                case "back": model.Navigate(); return;
                case "all": model.Navigate(manage: true); return;
                case "manage": model.Navigate(manage: !model.Manage); return;
                case "sort":
                    monitor.SetOrder(monitor.Settings.Sort == ListOrder.Custom ? ListOrder.Battery : ListOrder.Custom);
                    return;
                case "bluetooth": WindowsIntegration.OpenOfficial(Vendor.Other); return;
                case "refresh":
                    if (paused) model.Message("全部监控已暂停，可从托盘右键菜单恢复。");
                    else if (refreshes == 0) await RefreshAsync(true);
                    return;
                case "pause-all":
                    paused = !paused;
                    if (paused) Suspend();
                    else if (!sleeping) await WakeAsync();
                    model.Message(paused ? "全部监控已暂停。" : "已恢复监控。");
                    return;
                case "sleep": sleeping = true; Suspend(); return;
                case "wake":
                    sleeping = false;
                    if (!paused) await WakeAsync();
                    return;
            }
            if (id == null || monitor.Snapshot().FirstOrDefault(x => x.Id == id) is not { } card) return;
            switch (action)
            {
                case "save":
                    if (!model.TryEdit(out var changed))
                    {
                        model.Message("请设定 0–9999 的顺序，紧急阈值需低于低电阈值，低电阈值最大 95%。");
                        return;
                    }
                    monitor.Configure(id, changed);
                    model.Navigate();
                    return;
                case "retry":
                    if (card.Paused) model.Message("请先恢复监控。");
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
                case "pin":
                    if (card.Options.Hidden) monitor.Configure(id, card.Options with { Hidden = false });
                    monitor.Pin(card.Pinned ? null : id);
                    return;
                case "snooze":
                    monitor.Configure(id, card.Options with { SnoozeUntil = DateTimeOffset.UtcNow.AddHours(1) });
                    model.Message("此设备的提醒已延后 1 小时。");
                    return;
                case "merge":
                    if (model.MergeId is null) { model.Message("请先选择确认属于同一台设备的连接。"); return; }
                    if (!model.TryEdit(out var keep)) { model.Message("请检查提醒阈值和顺序。"); return; }
                    monitor.Configure(id, keep);
                    monitor.Merge(id, model.MergeId);
                    model.Navigate();
                    await RefreshAsync(true, id);
                    return;
                case "split":
                    monitor.Split(id);
                    model.Navigate(manage: true);
                    await RefreshAsync();
                    return;
                case "official":
                    if (!card.Device.IsBluetooth)
                    {
                        monitor.Configure(id, card.Options with { Paused = true });
                        model.Message("已暂停本设备。关闭官方工具后，可点击恢复监控。");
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

    private void Suspend()
    {
        rescan.Stop();
        monitor.Suspend();
        platform.Discovery.StopWatching();
    }

    private async Task WakeAsync()
    {
        platform.Discovery.StartWatching();
        await monitor.ResumeAsync();
        nextScan = DateTimeOffset.UtcNow.AddMinutes(1);
    }
}
