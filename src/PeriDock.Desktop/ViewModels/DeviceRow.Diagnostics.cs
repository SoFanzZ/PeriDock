using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class DeviceRow
{
    // Use only the stage reported by this channel. Windows access denial,
    // competition for a mailbox and an explicit device rejection differ.
    internal (string Access, string Result, string Next)? ReadAdvice
    {
        get
        {
            var c = card.Active;
            if (c.Device.IsBluetooth || c.Device.IsSystemGamepad || c.Device.ListenOnly) return null;
            bool activity = c is { PreviewEnabled: true, Device.AutomaticTrigger: AutomaticReadTrigger.Activity,
                ReadingMode: ReadingMode.Automatic or ReadingMode.Remembered };
            string resume = activity
                ? c.Device.Kind == DeviceKind.Keyboard ? "请轻按这把键盘的 Shift 键。" : "请移动这只鼠标。"
                : "请检查连接后重试。";
            if (c.ActivityCooling) resume = "查询冷却中，稍后" + resume;
            return c switch
            {
                { Error: Failure.Busy, ReadStage: ReadStage.SoftwareConflict } =>
                    ("软件冲突", "已暂缓查询", "请退出其他电量工具和对应的厂商驱动。" + resume),
                { Error: Failure.Unsupported, ReadStage: ReadStage.DeviceRejected } or
                { Error: Failure.PreviewDisabled, ReadingMode: ReadingMode.Protected, ReadStage: ReadStage.DeviceRejected } =>
                    ("设备拒绝", "没有有效电量", "设备明确拒绝了电量请求。请核对型号和固件，可尝试其他连接方式。"),
                { Error: Failure.AccessDenied, ReadStage: ReadStage.Open or ReadStage.Send or ReadStage.Receive } =>
                    ("访问受限", c.ReadStage switch
                    {
                        ReadStage.Open => "打开接口被拒绝",
                        ReadStage.Send => "发送请求被拒绝",
                        _ => "读取回复被拒绝"
                    }, "Windows 拒绝了接口访问。请检查权限，退出占用接口的软件后" +
                        (c.ActivityCooling ? "等查询冷却结束再点“重试”。" : "点“重试”。")),
                { Error: Failure.Timeout, ReadStage: ReadStage.Echo } =>
                    ("已发送查询", "仅收到回显", "只收到查询回显，尚无电量回复。" + resume),
                { Error: Failure.Timeout, ReadStage: ReadStage.Receive } =>
                    ("等待设备回复", "回复超时", "未及时收到有效电量回复。" + resume),
                { Error: Failure.Timeout, ReadStage: ReadStage.Send } =>
                    ("发送请求", "发送超时", "发送请求超时。请关闭占用接口的程序。" + resume),
                { Error: Failure.InvalidReport, ReadStage: ReadStage.Decode or ReadStage.Receive } =>
                    ("检查回复", "读数异常", "电量回复未通过校验。请核对型号和固件，可预览适配报告。"),
                { Error: Failure.Pending } when activity =>
                    ("活动后读取", c.ActivityCooling ? "查询冷却中" : "等待活动",
                        c.ActivityCooling || !SinglePreview ? resume : resume + "若仍在等待，可停用后选择“仅本次试读”。"),
                { Error: Failure.Timeout } when activity && c.ActivityCooling =>
                    ("活动后读取", "暂未响应", resume),
                { ExpiredReceiver: true } =>
                    ("接收器仍在", "读数已过期", "上次电量已过期，当前无法确认外设是否在线。请唤醒外设。"),
                _ => null
            };
        }
    }
}
