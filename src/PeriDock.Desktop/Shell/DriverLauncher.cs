using PeriDock.Application;

namespace PeriDock.Desktop.Shell;

// All calls originate on the UI dispatcher. Prevent double clicks while I/O is draining.
internal sealed class DriverLauncher(Func<string, Task<bool>> release, Action<string> restore, Action<string> open)
{
    private readonly HashSet<string> opening = new(StringComparer.Ordinal);
    internal const string InvalidAddress = "请填写完整的 http:// 或 https:// 网址，不含账号、密码或空格，最多 2048 个字符。";

    public async Task<string> OpenAsync(DeviceCard card, string address, Func<bool> stillRunning)
    {
        if (!DriverAddress.TryParse(address, out _)) return InvalidAddress;
        var bus = card.Device.BusId;
        if (!opening.Add(bus)) return "正在打开网页驱动，请稍候。";
        bool handoff = !card.Device.IsBluetooth && !card.Active.BusReleased;
        bool opened = false;
        try
        {
            if (handoff && !await release(bus)) return "接口尚未释放，暂未打开网页驱动。请稍后重试。";
            if (!stillRunning()) return "";
            open(address);
            opened = true;
            return card.Device.IsBluetooth ? "" : "已让出接口。关闭网页驱动后，可在设备详情中恢复监控。";
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException
            or System.IO.IOException or UnauthorizedAccessException)
        {
            return "网页驱动未能打开，请检查网址和 Windows 默认浏览器设置。";
        }
        finally
        {
            opening.Remove(bus);
            if (handoff && !opened && stillRunning()) restore(bus);
        }
    }
}
