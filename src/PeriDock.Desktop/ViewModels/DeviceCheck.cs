using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

// A diagnostic view over an existing snapshot. Nothing in this class can
// initiate discovery, open hardware or enable trials.
public sealed record DeviceCheck(string Link, string Access, string Result, string Next)
{
    internal static DeviceCheck For(DeviceRow row)
    {
        var c = row.Card.Active;
        var device = c.Device;
        bool receiver = device.Link == LinkKind.Receiver;
        bool offline = c.State == LinkState.Offline || c.Error == Failure.Disconnected;
        string connection = !c.Discovered ? "未发现" : offline ? "未连接" :
            c.WaitingForActivity ? "等待活动" : c.ExpiredReceiver ? "状态待确认" :
            c.State == LinkState.Online ? "已连接" : receiver ? "仅发现接收器" : "待确认";
        string link = $"{row.Link} · {connection}";
        DeviceCheck Check(string via, string result, string next) => new(link, via, result, next);
        if (row.Paused) return Check("暂停监控", "未检查", "恢复监控后再核对电量。");
        if (c.BusReleased) return Check("已让出接口", "未检查", "关闭厂商工具和网页，再点上方的“恢复”。");
        if (row.ActivityHint is { } hint)
            return Check("活动监听", c.ActivityProblem switch
            {
                ActivityIssue.ListenerUnavailable => "监听不可用",
                ActivityIssue.SourceUnclear => "来源待确认",
                _ => "读数已过期"
            }, hint);
        if (c.ReceiverReportsOffline)
            return Check("接收器已连接", "无线连接已断开", DeviceRow.ReceiverOfflineHint);
        if (receiver && !c.Discovered && c.State == LinkState.Offline)
            return Check("未检测到接收器", "没有当前读数", "请检查 USB 连接。重新插入后会自动检查。");
        if (offline || !c.Discovered)
            return Check("等待连接", "没有当前读数", receiver ? "确认接收器仍在，再唤醒外设。" : "唤醒设备并检查系统连接，之后再刷新。");
        if (row.ReadAdvice is { } issue) return Check(issue.Access, issue.Result, issue.Next);
        if (c.Error == Failure.Busy && device.BatteryProtocol == "DriverCore")
            return Check("接口被占用", "未读取", DeviceRow.SharedMouseHint(device));
        if (c.Error == Failure.Busy)
            return Check("接口被占用", "未读取", "关闭厂商工具和网页，保留当前连接，稍后重试。");
        if (c.Error == Failure.AccessDenied)
            return Check("访问受限", "未读取", device.IsBluetooth ? "请先在 Windows 中检查蓝牙访问权限。" : "关闭其他驱动工具，确认系统允许访问该设备。");
        if (c.WaitingAfterCharge)
            return c.WaitingForWindowsLevel
                ? Check("Windows 缓存", "等待新电量", "充电已结束，系统仍显示原来的百分比。等待读数更新，无需反复刷新。")
                : Check("蓝牙", "等待新电量", "充电已结束，设备还未报告新的百分比。无需反复刷新。");
        if (c.Error == Failure.Cached)
            return Check("Windows 缓存", "等待新读数", "系统数值和离线前相同。等待设备主动更新，不必连续刷新。");
        if (row.HasReading && c is { Error: Failure.None, Stale: false, State: LinkState.Online })
        {
            if (device.Link == LinkKind.BluetoothLE && c.DirectReadError == Failure.AccessDenied &&
                c.Current is [{ Value.Source: Origin.Windows }])
                return Check(row.Source, "已收到百分比", "蓝牙电池服务访问受限，当前显示 Windows 提供的电量。");
            return Check(row.Source, row.Card.Percent.HasValue ? "已收到百分比" : "已收到状态",
                row.Card.Active.Current.Count > 1 ? "逐一核对同一部件，充电盒和耳机的电量可分别变化。" :
                "如需对照，先让出接口，再用官方工具核对同一连接。");
        }
        if (device.ConflictingUsbIdentity)
            return Check("接口身份不一致", "电量归属待确认", "用“查找 USB”逐个核对连接。确认来源前不会试读。");
        if (device.UsbMatch == UsbMatch.Ambiguous)
            return Check("多个候选接口", "未尝试查询", "用“查找 USB”逐个核对接收器。仍有冲突时可预览适配报告。");
        if (device.UsbMatch == UsbMatch.LayoutMismatch && !device.StandardBatteryPreview)
            return Check("接口规格不同", "未尝试查询", "核对型号与硬件修订。不要套用同编号设备的试读规则。");
        if (device.UsbMatch == UsbMatch.IdentificationOnly && row.IndicatorGuide != null &&
            DeviceRow.KnownBlockedReceiver(device))
            return Check("仅识别接收器", "此修订未返回电量", "可切到已配对的蓝牙，或使用键盘点阵查看。反复刷新不会补出电量。");
        if (device.UsbMatch == UsbMatch.IdentificationOnly)
            return Check("只能识别连接", "电量暂不可读",
                device.Vendor == Vendor.NuPhy ? "可用蓝牙查看电量。绑定后各模式分别读取。" : "可核对其他连接方式，或预览适配报告。");
        if (row.Preview && !c.PreviewEnabled && c.ReadingMode != ReadingMode.Manual)
            return c.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered
                ? Check(DeviceRow.ReadingLabel(c), "尚未开始", "等待 USB 监听就绪后再试。可在上方停用。")
                : Check(DeviceRow.ReadingLabel(c), "未读取", "核对设备和接口，关闭其他驱动工具后再手动启用。");
        if (row.Preview && !c.PreviewEnabled)
            return device.ListenOnly
                ? Check("等待手动启用", "尚未监听", "关闭其他工具后点上方的监听按钮，再唤醒设备。监听不会发送指令。")
                : Check("等待手动启用", "尚未试读", row.MultiSlot
                    ? "关闭厂商工具、唤醒外设，再从上方选择已配对的通道。"
                    : "核对型号并关闭厂商工具，唤醒后在上方启用本次试读。");
        if (device.ListenOnly && c.PreviewEnabled)
            return Check("已在监听", "等待主动上报", "尝试唤醒或使用设备。连续刷新不会让设备提前上报。");
        if (c.Error == Failure.Unsupported && device.Link == LinkKind.Cable &&
            device.UsbProperty is UsbBatteryProperty.Conflicting or UsbBatteryProperty.Invalid)
            return Check("Windows 属性", device.UsbProperty == UsbBatteryProperty.Invalid ? "电量超出范围" : "读数不一致或来源不明",
                "已忽略无效数值。重新连接后再核对，仍有异常时可预览适配报告。");
        if (row.CanInspectEarbuds && c.Error is Failure.Unsupported or Failure.Unavailable or Failure.Pending)
            return Check("蓝牙已连接", "未确认电量", "点“查看附近广播”短时监听。未核实的广播只供对照，不会触发提醒。");
        if (c.Error == Failure.Unsupported)
            return Check(device.IsBluetooth ? "蓝牙" : "没有适用协议", "电量暂不可读",
                row.MultiSlot ? "核对所选通道是否已配对，并确认型号在目录中。" :
                device.IsBluetooth ? "确认 Windows 是否能显示电量，再对照设备提供的蓝牙服务。" :
                "在兼容性目录查找型号和 USB 编号。若未收录，可生成适配报告。");
        return Check(device.IsBluetooth ? "蓝牙" : row.Preview ? DeviceRow.ReadingLabel(c) : "自动读取",
            c.Stale ? "已过期" : c.Error == Failure.InvalidReport ? "读数无效" : "等待新读数",
            "关闭可能占用接口的程序，唤醒设备并重试一次。");
    }
}
