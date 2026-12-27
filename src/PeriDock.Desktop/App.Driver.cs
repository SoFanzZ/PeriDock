using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop;

internal enum DriverAction { Open, Restore }
internal readonly record struct DriverIntent(DriverAction Action, DeviceCard Shown, string? Channel = null);

public partial class App
{
    private async void HandleDriver(DriverIntent intent)
    {
        if (stopping) return;
        try
        {
            var id = intent.Shown.Id;
            if (intent.Action == DriverAction.Restore)
            {
                string? bus = monitor.TryRestoreForDriver(intent.Shown, intent.Channel);
                if (bus == null) model.Message("设备连接已变化，请重新确认。");
                else if (gate.Paused) model.Message("已取消让出接口。全局监控仍处于暂停状态。");
                else await RefreshAsync(true, id, restoredBus: bus);
                return;
            }
            if (intent.Action != DriverAction.Open) return;
            var card = monitor.Snapshot().FirstOrDefault(x => x.Id == id);
            if (card == null || !model.DriverCommandCurrent(card) || !DriverHandoff.SameCommand(intent.Shown, card))
            {
                model.Message("设备连接已变化，请重新确认。");
                return;
            }
            var custom = model.Selected?.Id == id ? model.CustomDriver : card.Options.DriverUrl;
            var address = custom ?? WindowsIntegration.DefaultDriverUrl(card.Device.Vendor);
            if (address == null) { model.Open(id, editDriver: true); return; }
            var notice = await drivers.OpenAsync(card, address, () => !stopping, intent.Channel);
            if (!stopping && (model.Home || model.Selected?.Id == id)) model.Message(notice);
        }
        catch (Exception ex)
        {
            log?.Write(LogEvent.Shell, DeviceErrors.From(ex));
            model.Message("操作未完成，请检查系统权限或稍后重试。");
        }
    }
}
