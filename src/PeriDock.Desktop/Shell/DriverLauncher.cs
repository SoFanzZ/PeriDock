using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.Shell;

// All calls originate on the UI dispatcher. Prevent double clicks while I/O is draining.
internal sealed class DriverLauncher(Func<DeviceCard, ChannelView, Task<IDriverLease?>> release, Action<string> open)
{
    private readonly HashSet<string> opening = new(StringComparer.Ordinal);
    private readonly HashSet<string> openingGroups = new(StringComparer.Ordinal);
    internal const string InvalidAddress = "请填写完整的 http:// 或 https:// 网址，不含账号、密码或空格，最多 2048 个字符。";

    public async Task<string> OpenAsync(DeviceCard card, string address, Func<bool> stillRunning,
        string? targetChannel = null)
    {
        if (!DriverAddress.TryParse(address, out _)) return InvalidAddress;
        var targets = DriverHandoff.Targets(card);
        if (targets.Length > 1 && targetChannel == null) return "有多个接口正在使用，请在“驱动”中选择要让出的接口。";
        var target = targetChannel == null ? targets.FirstOrDefault() :
            targets.FirstOrDefault(c => c.Device.Id == targetChannel);
        if (targetChannel != null && target == null) return "连接已变化，请重新选择接口。";
        var bus = target?.Device.BusId;
        if (openingGroups.Contains(card.Id) || bus != null && opening.Contains(bus) ||
            card.Channels.Any(c => c.BusReleased && opening.Contains(c.Device.BusId)))
            return "正在打开网页驱动，请稍候。";
        openingGroups.Add(card.Id);
        if (bus != null) opening.Add(bus);
        IDriverLease? lease = null;
        bool opened = false;
        try
        {
            if (target != null && (lease = await release(card, target)) == null)
                return "接口尚未释放或连接已变化，暂未打开网页驱动。请稍后重试。";
            if (!stillRunning()) return "";
            if (lease?.StillHeld == false)
                return "连接已变化，暂未打开网页驱动。请重新核对。";
            open(address);
            opened = true;
            return bus == null ? "" : "已让出接口。关闭网页驱动后，点设备卡上的“恢复”。";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
            or System.IO.IOException or UnauthorizedAccessException)
        {
            return "网页驱动未能打开，请检查网址和 Windows 默认浏览器设置。";
        }
        finally
        {
            openingGroups.Remove(card.Id);
            if (bus != null)
            {
                opening.Remove(bus);
                if (!opened && stillRunning()) lease?.Restore();
            }
        }
    }
}
