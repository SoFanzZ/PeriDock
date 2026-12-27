using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.Shell;

// All calls originate on the UI dispatcher. Prevent double clicks while I/O is draining.
internal sealed class DriverLauncher(Func<string, Task<bool>> release, Action<string> restore, Action<string> open)
{
    private readonly HashSet<string> opening = new(StringComparer.Ordinal);
    private readonly HashSet<string> openingGroups = new(StringComparer.Ordinal);
    internal const string InvalidAddress = "请填写完整的 http:// 或 https:// 网址，不含账号、密码或空格，最多 2048 个字符。";

    internal static bool SameCommand(DeviceCard shown, DeviceCard current)
    {
        if (ReferenceEquals(shown, current)) return true;
        if (shown.Id != current.Id || shown.Options.DriverUrl != current.Options.DriverUrl ||
            shown.Device.Vendor != current.Device.Vendor || shown.Channels.Count != current.Channels.Count) return false;
        foreach (var old in shown.Channels)
        {
            var next = current.Channels.FirstOrDefault(c => old.Device.Key == c.Device.Key);
            if (next == null || old.BusReleased != next.BusReleased) return false;
            if (old.Device.IsBluetooth || old.Device.IsSystemGamepad) continue;
            if (!old.SameConnection(next) || old.Discovered != next.Discovered || old.Paused != next.Paused ||
                old.PreviewEnabled != next.PreviewEnabled || old.Device.UsbMatch != next.Device.UsbMatch ||
                !old.Device.SameHardware(next.Device)) return false;
        }
        var before = Targets(shown);
        var after = Targets(current);
        return before.Length == after.Length && before.All(c => after.Any(c.SameConnection));
    }

    internal static bool StillHeld(ChannelView current, Endpoint target)
    {
        if (!current.Discovered || !current.BusReleased) return false;
        // Handing off deliberately closes the old session. A slot's temporary
        // label (e.g. a reported mouse name) can disappear with that session.
        return current.Device.SameHardware(target, releasingSlot: true);
    }

    internal static ChannelView[] Targets(DeviceCard card)
    {
        List<ChannelView>? targets = null;
        foreach (var member in card.Channels)
        {
            bool active = member.Device.Id == card.Device.Id;
            var channel = active ? card.Active : member;
            var device = channel.Device;
            if (!channel.Discovered || channel.BusReleased || channel.Paused || device.IsBluetooth ||
                device.IsSystemGamepad || device.DiscoveryError != Failure.None ||
                device.Vendor != Vendor.Other && card.Device.Vendor != Vendor.Other && device.Vendor != card.Device.Vendor)
                continue;
            // A system battery property, an idle trial or an identification-only
            // dongle does not hold a vendor interface. Live listeners count even
            // while their first status frame has not yet arrived.
            if (!channel.PreviewEnabled && (device.PreviewProtocol || device.SystemPercent.HasValue ||
                device.UsbMatch is UsbMatch.LayoutMismatch or UsbMatch.Ambiguous or UsbMatch.IdentificationOnly ||
                !active && device.UsbMatch != UsbMatch.VerifiedPath &&
                    !channel.Current.Any(c => c.Value.Source is Origin.VendorHid or Origin.StandardHid)))
                continue;
            if (targets?.Any(c => c.Device.BusId == device.BusId) == true) continue;
            (targets ??= []).Add(channel);
        }
        return targets?.ToArray() ?? [];
    }

    public async Task<string> OpenAsync(DeviceCard card, string address, Func<bool> stillRunning,
        string? targetChannel = null, Func<Endpoint, bool>? stillHeld = null)
    {
        if (!DriverAddress.TryParse(address, out _)) return InvalidAddress;
        var targets = Targets(card);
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
        bool opened = false;
        try
        {
            if (bus != null && !await release(bus)) return "接口尚未释放，暂未打开网页驱动。请稍后重试。";
            if (!stillRunning()) return "";
            if (target != null && stillHeld?.Invoke(target.Device) == false)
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
                if (!opened && stillRunning()) restore(bus);
            }
        }
    }
}
