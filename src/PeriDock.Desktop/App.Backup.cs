using System.IO;
using Microsoft.Win32;
using PeriDock.Application.Storage;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class App
{
    private async Task BackupAsync(string action)
    {
        if (panel == null || !model.SettingsOpen || model.BackupBusy) return;
        if (action != "backup-export" && writer == null)
        {
            model.Message("设置为只读，无法恢复备份。");
            return;
        }
        model.BackupBusy = true;
        try
        {
            switch (action)
            {
                case "backup-export":
                    var save = new SaveFileDialog
                    {
                        Title = "备份 PeriDock 设置", DefaultExt = ".json", AddExtension = true, OverwritePrompt = true,
                        FileName = $"PeriDock-settings-{DateTime.Now:yyyyMMdd}.json", Filter = "设置备份 (*.json)|*.json"
                    };
                    if (save.ShowDialog(panel) == true)
                        await SaveExportAsync(save.FileName, SettingsBackup.Export(monitor.Settings, model.BackupAliases));
                    break;
                case "backup-read":
                    var pick = new OpenFileDialog
                    {
                        Title = "选择 PeriDock 设置备份", CheckFileExists = true, Multiselect = false,
                        Filter = "设置备份 (*.json)|*.json"
                    };
                    if (pick.ShowDialog(panel) != true) return;
                    model.RestorePreview = null;
                    var backup = await SettingsBackup.ReadAsync(pick.FileName);
                    if (stopping || !model.SettingsOpen) return;
                    model.RestorePreview = monitor.Preview(backup);
                    model.Message("已读取备份，请核对下方预览。尚未更改设置。");
                    break;
                case "backup-apply":
                    if (model.RestorePreview is not { } preview || writer == null) return;
                    model.TaskbarEditor.Finish(false);
                    bool applied = await Task.Run(() => monitor.Restore(preview, writer));
                    if (stopping) return;
                    model.RestorePreview = null;
                    if (!applied)
                    {
                        model.Message("预览后有设置发生变化，请重新选择备份。");
                        return;
                    }
                    var current = monitor.Settings;
                    model.Theme = ThemePalette.For(current.Theme);
                    model.TransparentTaskbar = current.TransparentTaskbar;
                    model.TaskbarEditor.Load(current.Taskbar);
                    Render();
                    model.Message($"设置已恢复。更新了 {preview.Changed} 台设备，跳过 {preview.Skipped} 台。");
                    break;
            }
        }
        catch (InvalidDataException)
        {
            model.Message("备份格式、版本或内容无效，原设置未变。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            model.Message("无法完成文件操作，请检查目录权限和磁盘空间。");
        }
        finally { model.BackupBusy = false; }
    }
}
