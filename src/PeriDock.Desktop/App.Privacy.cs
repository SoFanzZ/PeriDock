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
            try { history = new JsonHistory(home).Load(DateTimeOffset.UtcNow, settings.HistoryDays); }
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
        monitor.SetHistory(enabled, days);
        if (history != null)
        {
            // Apply an approved shorter retention before another change can supersede the queued render.
            var snapshot = monitor.Capture();
            if (history.Observe(snapshot.Cards, snapshot.CapturedAt, days)) PublishHistory(history.Snapshot());
        }
        model.SetHistory(history, enabled, days);
        model.Message(enabled ? $"已开启本机电量历史，{model.RetentionLabel}。" : "已关闭历史记录并请求清空本机曲线。");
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
        await File.WriteAllTextAsync(dialog.FileName, text);
        model.Message("已保存在本机。没有上传任何信息。");
    }
}
