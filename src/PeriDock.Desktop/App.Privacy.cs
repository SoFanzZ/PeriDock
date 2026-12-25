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

    private void InitializeHistory(Preferences settings)
    {
        if (settings.HistoryEnabled)
        {
            try
            {
                var now = DateTimeOffset.UtcNow;
                history = new JsonHistory(home).Load(now, settings.HistoryDays);
                history.SetPaused(settings.HistoryPaused, now);
            }
            catch (Exception)
            {
                model.Message("历史文件无法读取，已停止记录并保留原文件。关闭历史可清空后重新启用。");
            }
        }
        model.SetHistory(history, settings.HistoryEnabled, settings.HistoryDays);
    }

    private void PublishHistory(HistorySnapshot? snapshot)
    {
        if (historyWriter is null)
        {
            historyWriter = new LatestWriter<HistorySnapshot?>(new JsonHistory(home).Save);
            historyWriter.Failed += () => PostMessage("历史文件操作失败，请检查本机目录权限。");
        }
        historyWriter.Publish(snapshot);
    }

    private bool AskHistoryChange(string question) =>
        panel != null && MessageBox.Show(panel, question, "电量历史",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void ConfigureHistory(bool enabled, int days)
    {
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
            history = null;
            PublishHistory(null);
        }
        else if (!model.HistoryEnabled)
            history = new BatteryHistory(null, DateTimeOffset.UtcNow);
        monitor.SetHistory(enabled, days, history?.Paused == true);
        if (history != null)
        {
            // Apply an approved shorter retention before another change can supersede the queued render.
            var snapshot = monitor.Capture();
            if (history.Observe(snapshot.Cards, snapshot.CapturedAt, days)) PublishHistory(history.Snapshot());
        }
        model.SetHistory(history, enabled, days);
        model.Message(!enabled ? "已关闭历史记录并请求清空本机曲线。" :
            model.HistoryPaused ? model.HistoryStatus : $"已开启本机电量历史，{model.RetentionLabel}。");
    }

    private void ToggleHistoryPause()
    {
        if (history == null || writer == null) return;
        history.SetPaused(!history.Paused, DateTimeOffset.UtcNow);
        int days = model.RetentionDays;
        monitor.SetHistory(true, days, history.Paused);
        model.SetHistory(history, true, days);
        model.Message(history.Paused ? model.HistoryStatus : "已恢复记录，从下次实测开始。");
    }

    private void ClearHistory(DeviceCard card)
    {
        if (history == null || writer == null || model.Selected?.Id != card.Id || !model.ShowHistory ||
            !AskHistoryChange($"确定清除“{card.Title}”所有已关联连接和部件的本机电量历史吗？此操作无法撤销。")) return;
        int count = history.ClearDevice(card, monitor.Settings, DateTimeOffset.UtcNow);
        if (count > 0) PublishHistory(history.Snapshot());
        model.SetHistory(history, true, model.RetentionDays);
        model.Message(count == 0 ? "本设备没有可清除的记录。" : "已清除本设备的历史，其他设备未变。");
    }

    private async Task ExportHistoryAsync()
    {
        if (panel == null || model.Chart is not { HasSamples: true } chart) return;
        var dialog = new SaveFileDialog
        {
            Title = $"导出{chart.RangeLabel}的当前部件电量记录", FileName = "PeriDock-history.csv",
            Filter = "电量记录 (*.csv)|*.csv", AddExtension = true, DefaultExt = ".csv", OverwritePrompt = true
        };
        if (dialog.ShowDialog(panel) != true) return;
        // Freeze the visible selection even if a newer sample arrives while the dialog is open.
        await SaveExportAsync(dialog.FileName, LocalExport.HistoryCsv(chart.Points, chart.Connection, chart.Position));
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
