using System.IO;
using System.Security.Cryptography;
using PeriDock.Application.Storage;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class App
{
    private async Task RestorePointAsync(string action)
    {
        if (panel == null || !model.SettingsOpen || model.BackupBusy) return;
        if (writer is not { } sink)
        {
            model.Message("当前为只读模式，不能覆盖本机恢复点或设置。");
            return;
        }
        var points = new RestorePointStore(home);
        model.BackupBusy = true;
        try
        {
            switch (action)
            {
                case "point-create":
                    model.ReviewPoint();
                    model.Message("");
                    break;
                case "point-read" or "point-before":
                    bool previous = action == "point-before";
                    model.DismissPoint();
                    var review = await Task.Run(() =>
                    {
                        var snapshot = monitor.Settings;
                        return LocalRestore.Preview(points.Read(previous, snapshot.AlternateRollback == true), snapshot);
                    });
                    if (stopping || !model.SettingsOpen) return;
                    model.ReviewPoint(review, previous);
                    model.Message("");
                    break;
                case "point-confirm" when model.ShowLocalPreview:
                    if (model.LocalPreview is not { } preview)
                    {
                        await Task.Run(() => points.Write(LocalRestore.Capture(monitor.Settings, DateTimeOffset.UtcNow), false));
                        if (stopping) return;
                        model.DismissPoint();
                        model.Message("已加密保存在本机。换用新版本后可在此恢复。");
                        return;
                    }
                    if (model.TemplatePending)
                    {
                        model.Message("新设备提醒有未应用的修改，请先应用或撤销，再恢复本机设置。");
                        return;
                    }
                    model.TaskbarEditor.Finish(false);
                    bool rollback = model.PreviousPoint;
                    var done = await Task.Run(() => monitor.RestoreLocal(preview, sink,
                        rollback ? null : (data, alternate) => points.Write(data, true, alternate)));
                    if (stopping) return;
                    model.DismissPoint();
                    if (!done)
                    {
                        model.Message("预览后有设置变化，请重新预览。");
                        return;
                    }
                    if (!rollback && !preview.ChangesProfile)
                    {
                        model.Message("当前设置与恢复点一致，已保留上次回退点。");
                        return;
                    }
                    ExpireBinding();
                    var current = monitor.Settings;
                    model.SetAutomaticReading(current.AutomaticReading, writable: true);
                    model.SetReminderDefaults(current.Reminders);
                    model.RestoreSections(current.Expansion);
                    model.Theme = ThemePalette.For(current.Theme);
                    model.TransparentTaskbar = current.TransparentTaskbar;
                    model.TaskbarEditor.Load(current.Taskbar);
                    ProcessSnapshot();
                    model.Message(rollback ? "已回到上次恢复前的设置。" : "已恢复本机设置。需要撤销时请选择“回退”。");
                    break;
            }
        }
        catch (Exception ex) when (action is "point-before" or "point-read" && ex is FileNotFoundException or DirectoryNotFoundException)
        {
            model.Message(action == "point-before" ? "还没有可回退的副本。" : "还没有本机恢复点，请先创建。");
        }
        catch (CryptographicException)
        {
            model.Message("无法使用本机当前账户保护或读取此恢复点，未更改设置。");
        }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or IOException)
        {
            model.Message("操作未完成，请检查恢复点、磁盘空间和目录权限。");
        }
        finally { model.BackupBusy = false; }
    }
}
