using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record OtherReadingAction(string Connection, string Action, string Description, PreviewIntent Intent)
{
    public string AccessibleName => $"{Action} · {Connection}";
}

public sealed record ReadingControls(string Connection, string Description, IReadOnlyList<OtherReadingAction> Buttons);

public sealed partial class DeviceRow
{
    private bool CanStopReading => card.Active.PreviewEnabled ||
        card.Active.ReadingMode is ReadingMode.Remembered or ReadingMode.Automatic;
    public bool CanRememberReading => SinglePreview && card.Active.CanRememberReading && !Paused &&
        !card.Active.BusReleased && card.Active.ReadingMode is not (ReadingMode.Automatic or ReadingMode.Remembered);
    public PreviewIntent RememberChange => PreviewChange with { Enable = true, Remember = true };
    private static string RememberCaption(Endpoint device) => device.AutomaticTrigger switch
    {
        AutomaticReadTrigger.Activity => "活动后读取",
        AutomaticReadTrigger.Push => "始终监听",
        _ => device.ListenOnly ? "始终监听" : "始终读取"
    };
    public string RememberAction => RememberCaption(card.Device);
    public string PreviewAction => CanStopReading ? StopAction(card.Active)
        : CanRememberReading ? card.Device.ListenOnly ? "仅本次监听" : "仅本次试读"
        : card.Device.StandardBatteryPreview ? "本次连接读取标准电量"
        : card.Device.ListenOnly ? "本次连接监听电量" : "本次连接试读电量";

    private static string StopAction(ChannelView channel) =>
        channel.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered
            ? channel.Device.ListenOnly ? "停用自动监听" : "停用自动读取"
            : channel.Device.StandardBatteryPreview ? "停止读取标准电量"
            : channel.Device.ListenOnly ? "停止监听电量" : "停止试读电量";

    internal static string ReadingLabel(ChannelView c) => c.ReadingMode switch
    {
        ReadingMode.Automatic or ReadingMode.Remembered when c.Device.AutomaticTrigger == AutomaticReadTrigger.Activity
            => "活动后读取",
        ReadingMode.Automatic => c.Device.ListenOnly ? "自动监听" : "自动读取",
        ReadingMode.Remembered => c.Device.ListenOnly ? "始终监听" : "始终读取",
        ReadingMode.Protected when !c.PreviewEnabled => "异常停用",
        ReadingMode.Disabled when !c.PreviewEnabled => c.Device.ListenOnly ? "自动监听已停用" : "自动读取已停用",
        _ when c.PreviewEnabled => c.Device.ListenOnly ? "本次监听" : "本次试读",
        _ when c.Device.ListenOnly => "仅监听状态",
        _ => "手动试读"
    };

    internal string ReadingHint(bool writable)
    {
        if (!SinglePreview) return !writable && (PreviewIntent.OtherStops(card).Any() || PreviewIntent.OtherStarts(card).Any())
            ? "设置只读，修改仅在本次运行有效。" : "";
        var channel = card.Active;
        if (channel.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered && channel.PreviewEnabled)
        {
            var suffix = writable ? "" : " 设置只读，停用仅本次有效。";
            if (channel.Device is { StandardBatteryPreview: true, Method: BatteryMethod.PassiveReport })
                return "定时短暂监听独立电量报告，不发送指令。设备未主动上报时可能没有读数。" + suffix;
            if (channel.Device.BatteryProtocol == "RazerFeature")
                return (channel.Device.Link == LinkKind.Receiver ? "移动鼠标后读取电量，静置时不查询。" : "已启用有线电量读取。") +
                    "自动读取不额外查询充电状态。" + suffix;
            if (channel.Device is { BatteryProtocol: "HidPlus", ReceiverSlots: 1 })
                return "移动鼠标后核对接收器和设备身份。仅在确认是单槽鼠标时读取。" + suffix;
            if (channel.Device.AutomaticTrigger == AutomaticReadTrigger.Activity)
                return (channel.Device.Kind == DeviceKind.Keyboard
                    ? "轻按这把键盘的 Shift 键即可读取，空闲时不查询。"
                    : "移动这只鼠标后按需读取，空闲时不查询。") + suffix;
            if (channel.Device.AutomaticTrigger == AutomaticReadTrigger.Push)
                return "只接收设备上报，首次读数可能要等电量变化。停用后可手动试读。" + suffix;
        }
        if (channel.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered)
            return ReadingLabel(channel) + (writable ? " · 停用后，重新连接也不会自动开启。" : " · 设置只读，停用仅在本次运行有效。");
        if (!channel.PreviewEnabled && channel.ReadingMode == ReadingMode.Protected &&
            channel.Device is { BatteryProtocol: "HidPlus", ReceiverSlots: 1 })
            return "无法确认是原来的单槽鼠标，已暂停自动读取。核对配对后可手动试读。";
        if (!channel.PreviewEnabled && channel.ReadingMode == ReadingMode.Protected)
            return "接口有变化或读数异常，已停用。请核对设备和接口后再试。";
        if (channel.AutomaticCandidate && !channel.CanRememberReading)
            return "读取设置已达上限。可在设置中整理旧连接。";
        if (!CanRememberReading) return "";
        if (!writable) return "设置只读，仅能在本次连接中启用。";
        if (channel.Device.AutomaticTrigger is AutomaticReadTrigger.Push or AutomaticReadTrigger.Activity)
            return $"“{RememberAction}”会保留节能方式。“仅本次试读”会主动查询。";
        if (!channel.PreviewEnabled && channel.ReadingMode == ReadingMode.Disabled)
            return $"{ReadingLabel(channel)}。选择“{RememberAction}”可重新开启。";
        if (!channel.PreviewEnabled && channel.AutomaticCandidate)
            return $"此接口支持自动试读。也可选择“{RememberAction}”单独记住这条连接。";
        var once = channel.PreviewEnabled ? ReadingLabel(channel) + " · " : "";
        return once + $"“{RememberAction}”会在同一接口重连时自动启用。";
    }

    // A bound receiver can remain authorized while its cable supplies the displayed reading.
    // Re-use the same per-mode numbering as the binding list, including offline members.
    public IReadOnlyList<OtherReadingAction> OtherReadingActions
    {
        get
        {
            if (card.Channels.Count < 2) return [];
            List<OtherReadingAction>? actions = null;
            BoundModeRow[]? modes = null;
            foreach (var intent in PreviewIntent.OtherStops(card).Concat(PreviewIntent.OtherStarts(card)))
            {
                var c = card.Channels.FirstOrDefault(x => x.Device.Id == intent.Channel);
                if (c == null) continue;
                // A sibling on the same receiver already has a stop button in the slot grid.
                if (MultiSlot && CanStartOrStopPreview && intent.Slot > 0 && intent.Slot <= card.Device.ReceiverSlots &&
                    card.Device.BusId == c.Device.BusId && (card.Active.EnabledSlots & 1 << (intent.Slot - 1)) != 0)
                    continue;
                modes ??= BoundModeRow.For(card);
                var mode = modes.FirstOrDefault(m => m.Id == intent.Channel);
                string name = $"{mode?.Name ?? LinkName(c.Device.Link)} · {mode?.Model ?? c.Device.Label ?? c.Device.Name}";
                var description = ReadingLabel(c);
                if (c.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered)
                    description += (c.PreviewEnabled ? "" : " · 等待就绪") + "\n停用后重连也不会开启";
                else if (c.ReadingMode == ReadingMode.Protected && !c.PreviewEnabled)
                    description += " · 请先核对型号和接口";
                var caption = !intent.Enable ? StopAction(c) :
                    intent.Remember ? RememberCaption(c.Device) :
                    c.Device.ListenOnly ? "仅本次监听" : "仅本次试读";
                (actions ??= []).Add(new(name, caption, description, intent));
            }
            return actions ?? [];
        }
    }

    internal bool AcceptsPreview(PreviewIntent intent)
    {
        if (intent.Channel != card.Device.Id)
            return OtherReadingActions.Any(action => action.Intent == intent);
        if (intent.Enable && (Paused || card.Active.BusReleased)) return false;
        if (intent.Remember) return CanRememberReading && intent == RememberChange;
        if (!CanStartOrStopPreview || (MultiSlot ? intent.Slot < 1 || intent.Slot > card.Device.ReceiverSlots : intent.Slot != 0))
            return false;
        return intent == PreviewIntent.From(card, intent.Slot);
    }
}
