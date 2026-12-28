using System.IO;
using System.Windows;
using Microsoft.Win32;
using PeriDock.Application;
using PeriDock.Application.Storage;

namespace PeriDock.Desktop;

public partial class App
{
    private BatteryHistory? history;
    private LatestWriter<HistorySnapshot?>? historyWriter;

    private ViewModels.Trend? ReadHoverHistory(TaskbarDevice tile)
    {
        if (stopping || gate.Paused || history is not { Paused: false }) return null;
        var state = monitor.Capture();
        return ViewModels.Trend.ForHover(history, state.Cards.FirstOrDefault(c => c.Id == tile.Id), tile, state.CapturedAt);
    }

    private void InitializeHistory(Preferences settings)
    {
        var archive = new JsonHistory(home);
        model.HistoryFilePending = !settings.HistoryEnabled && archive.MayHaveArchive;
        if (settings.HistoryEnabled)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                history = archive.Load(now, settings.HistoryDays);
                history.RestoreParts(settings);
                history.SetPaused(settings.HistoryPaused, now);
            }
            catch (Exception)
            {
                model.Message("历史文件无法读取，已停止记录并保留原文件。关闭历史可清空后重新启用。");
            }
        }
        model.SetHistory(history, settings.HistoryEnabled, settings.HistoryDays);
    }

    private LatestWriter<HistorySnapshot?> HistoryWriter()
    {
        if (historyWriter is null)
        {
            historyWriter = new LatestWriter<HistorySnapshot?>(new JsonHistory(home).Save);
            historyWriter.Failed += () => PostMessage("历史文件操作失败，请检查本机目录权限。");
        }
        return historyWriter;
    }

    private void PublishHistory(HistorySnapshot snapshot)
    {
        taskbar?.HistoryChanged();
        HistoryWriter().Publish(snapshot);
    }

    private async Task CommitHistoryAsync(HistorySnapshot? snapshot, Action<bool> complete)
    {
        // While this runs the dispatcher may continue to show fresh readings,
        // but cannot queue an automatic snapshot of the old archive over the edit.
        model.HistoryBusy = true;
        try
        {
            bool written = await HistoryWriter().PublishConfirmedAsync(snapshot);
            // Swap the book on this dispatcher turn, before lifting the guard.
            if (!stopping) complete(written);
        }
        finally
        {
            model.HistoryBusy = false;
            if (!stopping) ScheduleSnapshot();
        }
    }

    private bool AskHistoryChange(string question) =>
        panel != null && MessageBox.Show(panel, question, "电量历史",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private async Task RemoveHistoryFileAsync(bool retry)
    {
        if (writer == null || model.HistoryBusy || model.HistoryEnabled || history != null) return;
        if (retry && (!model.HistoryFilePending ||
            !AskHistoryChange("确定清空以前的本机电量历史文件吗？此操作无法撤销。"))) return;
        // Persist the opt-out before irreversibly deleting the archive. If the
        // process stops between these steps, the next launch stays opted out
        // and offers to finish cleanup.
        model.HistoryBusy = true;
        try
        {
            if (retry) monitor.SetHistory(false, model.RetentionDays);
            bool confirmed = await writer.ConfirmPendingAsync();
            if (stopping) return;
            if (!confirmed)
            {
                model.HistoryFilePending = true;
                model.Message("本次已停止记录，但关闭选项未能保存，原文件仍保留。请检查目录权限后重试清空。");
                return;
            }
        }
        finally { model.HistoryBusy = false; }
        await CommitHistoryAsync(null, removed =>
        {
            model.HistoryFilePending = !removed;
            model.Message(removed ? "已关闭历史记录并清空本机曲线。" :
                "记录已停止，旧文件未能清空。请检查文件占用与权限，再到“设备与历史”清空旧记录。");
        });
    }

    private async Task ConfigureHistoryAsync(bool enabled, int days)
    {
        if (!model.CanToggleHistory) return;
        if (writer == null)
        {
            model.SetHistory(history, model.HistoryEnabled, monitor.Settings.HistoryDays);
            model.Message("当前配置只读，暂时无法修改历史设置。");
            return;
        }
        if (enabled && model.HistoryEnabled && history == null)
        {
            model.Message("历史文件无法读取，已保留原文件，暂时无法调整保留时间。");
            return;
        }
        if (!model.ConfirmHistoryChange(enabled, days, AskHistoryChange)) return;
        if (!enabled)
        {
            // Do not resume logging just because an existing archive is locked.
            history = null;
            taskbar?.HistoryChanged(clear: true);
            monitor.SetHistory(false, days);
            model.SetHistory(null, false, days);
            await RemoveHistoryFileAsync(retry: false);
            return;
        }
        if (!model.HistoryEnabled && new JsonHistory(home).MayHaveArchive)
        {
            model.HistoryFilePending = true;
            model.SetHistory(null, false, model.RetentionDays);
            model.Message("本机还有以前的历史文件，请先在“设备与历史”中确认清空。");
            return;
        }
        bool shrink = model.HistoryEnabled && days < model.RetentionDays;
        var next = shrink ? history!.CopyForEdit() : history ?? new BatteryHistory(null, DateTimeOffset.UtcNow, clock: TimeProvider.System);
        var snapshot = monitor.Capture();
        bool changed = next.Observe(snapshot.Cards, snapshot.CapturedAt, days);
        // Verify the on-disk retention even when the in-memory book was
        // already pruned but a previous automatic write may have failed.
        if (shrink)
        {
            await CommitHistoryAsync(next.Snapshot(), written =>
            {
                if (!written)
                {
                    model.Message("历史文件写入失败，已保留原记录和保留时间。请检查文件权限后重试。");
                    return;
                }
                ApplyHistory(next, days);
                taskbar?.HistoryChanged(clear: true);
            });
            return;
        }
        ApplyHistory(next, days);
        if (changed) PublishHistory(next.Snapshot());
    }

    private void ApplyHistory(BatteryHistory next, int days)
    {
        history = next;
        monitor.SetHistory(true, days, next.Paused);
        model.SetHistory(next, true, days);
        model.Message(model.HistoryPaused ? model.HistoryStatus : $"已开启本机电量历史，{model.RetentionLabel}。");
    }

    private void ToggleHistoryPause()
    {
        if (history == null || writer == null || model.HistoryBusy) return;
        history.SetPaused(!history.Paused, DateTimeOffset.UtcNow);
        taskbar?.HistoryChanged(clear: true);
        int days = model.RetentionDays;
        monitor.SetHistory(true, days, history.Paused);
        model.SetHistory(history, true, days);
        model.Message(history.Paused ? model.HistoryStatus : "已恢复记录，从下次实测开始。");
    }

    private async Task ClearHistoryAsync(DeviceCard card)
    {
        if (history == null || writer == null || model.HistoryBusy || model.Selected?.Id != card.Id || !model.ShowHistory ||
            !AskHistoryChange($"确定清除“{card.Title}”所有已关联连接和部件的本机电量历史吗？此操作无法撤销。")) return;
        if (stopping || history == null || model.HistoryBusy || !model.ShowHistory || model.Selected?.Id != card.Id ||
            monitor.GetHistoryClearSettings(card) is not { } reviewed)
        {
            model.Message("设备或连接已变化，未清除历史。请重新核对。");
            return;
        }
        var next = history.CopyForEdit();
        int count = next.ClearDevice(card, reviewed, DateTimeOffset.UtcNow);
        if (count == 0) { model.Message("本设备没有可清除的记录。"); return; }
        await CommitHistoryAsync(next.Snapshot(), written =>
        {
            if (!written)
            {
                model.Message("未能清除历史，原记录已保留。请检查文件占用与权限后重试。");
                return;
            }
            history = next;
            taskbar?.HistoryChanged(clear: true);
            model.SetHistory(history, true, model.RetentionDays);
            if (model.Selected?.Id == card.Id) model.Message("已清除本设备的历史，其他设备未变。");
        });
    }

    private async Task ExportHistoryAsync()
    {
        if (panel == null || model.HistoryBusy || model.Chart is not { HasSamples: true } chart) return;
        var dialog = new SaveFileDialog
        {
            Title = $"导出{(chart.Combined ? "全部连接" : ViewModels.DeviceRow.LinkName(chart.Connection))}{chart.RangeLabel}的所选部件记录", FileName = "PeriDock-history.csv",
            Filter = "电量记录 (*.csv)|*.csv", AddExtension = true, DefaultExt = ".csv", OverwritePrompt = true
        };
        if (dialog.ShowDialog(panel) != true) return;
        // Freeze the visible selection even if a newer sample arrives while the dialog is open.
        await SaveExportAsync(dialog.FileName, LocalExport.HistoryCsv(chart.Points, chart.Connection, chart.Position,
            chart.Combined ? chart.PointLinks : null));
    }

    private async Task SaveExportAsync(string path, string text)
    {
        if (string.Equals(Path.GetDirectoryName(Path.GetFullPath(path))?.TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(home).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            model.Message("请选择应用数据目录以外的位置，避免覆盖运行中的文件。");
            return;
        }
        try
        {
            await LocalExport.SaveAsync(path, text);
            model.Message("已保存在本机。没有上传任何信息。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            model.Message("文件未保存，请检查可用空间、写入权限或文件是否被占用。");
        }
    }

    private async Task ExportAsync()
    {
        // Prompt for a destination only after preview. Export precisely the text the user has reviewed.
        string text = model.DiagnosticPreview;
        if (text.Length == 0 || panel == null) return;
        var dialog = new SaveFileDialog
        {
            Title = "保存脱敏诊断", FileName = "PeriDock-diagnostic.json", Filter = "JSON 文件 (*.json)|*.json",
            OverwritePrompt = true, AddExtension = true, DefaultExt = ".json"
        };
        if (dialog.ShowDialog(panel) != true) return;
        await SaveExportAsync(dialog.FileName, text);
    }
}
