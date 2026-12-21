using System.ComponentModel;
using System.Globalization;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed record ReleasedInterface(string ChannelId, string Caption);

public sealed class DeviceRow : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs AllProperties = new(string.Empty);
    private DeviceCard card;
    private DateTimeOffset now;
    private RecordedCell? minimum;
    private RecordedCell? Previous { get; set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    public DeviceRow(DeviceCard card, DateTimeOffset now)
    {
        this.card = card;
        Update(card, now);
    }

    internal void Update(DeviceCard value, DateTimeOffset at)
    {
        card = value;
        now = at;
        minimum = card.Active.Current.MinBy(x => x.Value.Percent ?? 101);
        Previous = card.Active.Last.MaxBy(x => x.EvidenceAt);
        IsLow = card.IsLow;
        IsCritical = card.IsCritical;
        PropertyChanged?.Invoke(this, AllProperties);
    }

    public DeviceCard Card => card;
    public string Id => card.Id;
    public string Title => card.Title;
    public string SystemName => card.Device.Name;
    public int? Percent => minimum?.Value.Percent;
    public bool ShowProgress => Percent != null;
    public int BarValue => Percent ?? 0;
    public bool Hidden => card.Options.Hidden;
    public bool Paused => card.Paused;
    public bool Pinned => card.Pinned;
    public string PauseText => card.Options.Paused ? "恢复监控" : "暂停监控";
    public string HideText => Hidden ? "取消隐藏" : "隐藏设备";
    public string PinText => Pinned ? "取消固定" : "固定到托盘";
    public bool Preview => card.Device.PreviewProtocol;
    public string PreviewAction => card.Active.PreviewEnabled ? "停用试验协议" : "本次连接启用试验协议";
    public bool ShowCharge => Current != null && Current.Charge != ChargeState.Charging;
    public string CompactCharge => Current?.Charge == ChargeState.Unknown ? "充电未知" : Charge;
    public bool Online => !Paused && card.Active.State == LinkState.Online;
    public bool IsLow { get; private set; }
    private bool IsCritical { get; set; }
    public bool Combined => card.CanSplit;
    public bool HasReleasedChannel => card.Channels.Any(c => c.BusReleased);
    public IEnumerable<ReleasedInterface> ReleasedInterfaces => card.Channels.Where(c => c.BusReleased)
        .DistinctBy(c => c.Device.BusId).Select(c => new ReleasedInterface(c.Device.Id,
            $"恢复 {LinkName(c.Device.Link)} · {c.Device.Label ?? c.Device.Name}"));
    public string ChannelDetails
    {
        get
        {
            var lines = card.Channels.Select(c =>
                $"{LinkName(c.Device.Link)}  ·  {(c.BusReleased ? "已让出接口" : c.Paused ? "已暂停" : c.Percent is int n ? $"{n}%" :
                    c.Stale ? "已过期" : FailureText(c.Error))}  ·  {Age(c.LastSuccess)}");
            if (card.UndiscoveredChannels > 0) lines = lines.Append($"另有 {card.UndiscoveredChannels} 条已关联的连接暂未发现。");
            return string.Join(Environment.NewLine, lines);
        }
    }
    public string Value => Percent is int n ? $"{n}%" : FormatValue(Current);
    public string Link => LinkName(card.Device.Link);
    public string Kind => card.Device.Kind switch
    {
        DeviceKind.Mouse => "鼠标", DeviceKind.Keyboard => "键盘", DeviceKind.Headset => "耳机",
        DeviceKind.Receiver => "接收器", _ => "设备"
    };

    public static string LinkName(LinkKind link) => link switch
    {
        LinkKind.Bluetooth => "蓝牙", LinkKind.BluetoothLE => "低功耗蓝牙",
        LinkKind.Receiver => "2.4G", LinkKind.Cable => "USB 有线",
        LinkKind.NearLink => "星闪", _ => "USB HID"
    };

    public static string FailureText(Failure error) => error switch
    {
        Failure.Unsupported => "暂未适配", Failure.AccessDenied => "权限不足",
        Failure.Busy => "接口被占用", Failure.Timeout => "暂未响应",
        Failure.Disconnected => "未连接", Failure.InvalidReport => "读数异常",
        Failure.Pending => "读数待确认", Failure.Unavailable => "等待更新",
        Failure.Cached => "等系统更新", Failure.PreviewDisabled => "试验协议", Failure.SystemError => "系统读取失败", _ => "未知"
    };

    public static string SourceName(Origin source) => source switch
    {
        Origin.Windows => "系统报告", Origin.Gatt => "蓝牙电池服务", Origin.PassiveHid => "被动报告",
        Origin.StandardHid => "标准 HID", _ => "厂商 HID"
    };

    private static string FormatValue(Cell? cell) => cell switch
    {
        { Percent: int n } => $"{n}%",
        { Tier: BatteryTier.Empty } => "耗尽", { Tier: BatteryTier.Low } => "低",
        { Tier: BatteryTier.Medium } => "中", { Tier: BatteryTier.High } => "高",
        { Tier: BatteryTier.Full } => "满", { Volts: decimal v } => $"{v:0.##} V", _ => "--"
    };

    private static string ChargeName(ChargeState charge) => charge switch
    {
        ChargeState.Charging => "充电中", ChargeState.NotCharging => "未充电",
        ChargeState.Discharging => "放电中", ChargeState.Full => "已充满", _ => "充电状态未知"
    };

    private Cell? Current => minimum?.Value;

    public string Status => !card.Options.Paused && card.Active.BusReleased ? "已让出接口" : Paused ? "已暂停" : card.Active.Stale ? "读数已过期" :
        card.Active.Error != Failure.None ? FailureText(card.Active.Error) :
        !Online ? "状态未知" : Current?.Charge == ChargeState.Charging ? "充电中" :
        IsCritical ? "电量紧急" : IsLow ? "电量偏低" : "已连接";

    public string StatusColor => !Online || Current is null ? "#586B80" : IsCritical ? "#AF2636" :
        IsLow ? "#984707" : "#006C59";
    public string StatusFill => !Online || Current is null ? "#EBEEF3" : IsCritical ? "#FFEBEC" :
        IsLow ? "#FEF1DB" : "#DAF5EC";

    public string ValueColor => Current is null ? "#63768D" : IsCritical ? "#C53843" :
        IsLow ? "#AF5100" : "#00775F";

    public string AccessibleName => $"{Title}，{Kind}，{Link}，{(Current == null ? "暂无有效电量" : Value)}，{Status}" +
        (ShowCharge ? $"，{Charge}" : "") + (Pinned ? "，已固定到托盘" : "") + (Hidden ? "，已隐藏" : "");

    public string Detail => Current is { } cell
        ? $"{Link}  ·  {SourceName(cell.Source)}  ·  {Age(minimum?.EvidenceAt)}"
        : Previous is { } sample ? $"{Link}  ·  {(sample.EvidenceAt is null ? "系统缓存" : "上次")} {FormatValue(sample.Value)}{(sample.EvidenceAt is null ? "" : "  ·  " + Age(sample.EvidenceAt))}"
        : $"{Link}  ·  暂无读数";
    public string Charge => Current is { } value ? ChargeName(value.Charge) : "充电状态未知";
    public string Power => Current?.Power switch
    {
        PowerSource.External => "外接电源", PowerSource.Battery => "电池供电", _ => "供电来源未知"
    };
    public string LastSuccess => card.Active.LastSuccess is not { } date ? "暂无记录" : date > now ? "时间异常" :
        date.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    public string Source => Current is { } c ? SourceName(c.Source) : Previous is { } p ? SourceName(p.Value.Source) + "（历史）" : "--";

    public string Explanation => !card.Options.Paused && card.Active.BusReleased ?
        "这个接口已交给官方工具，监控暂时停止。" :
        Paused ? "已停止主动读取和低电提醒。恢复后会重新检查连接。" :
        card.Active.Stale ? "现有读数已超时，暂不参与最低电量和提醒。" : card.Active.Error switch
        {
            Failure.Cached => "设备已连接，Windows 返回的数值仍与离线缓存相同。等待系统更新，暂不参与最低电量和提醒。",
            Failure.PreviewDisabled => "此协议仅通过报文回放。请先核对型号与连接方式，启用后只查询状态。拔出、锁屏或暂停全部监控后需重新启用。",
            Failure.AccessDenied => "请检查蓝牙授权和设备访问权限。其他设备仍会更新。",
            Failure.Busy => "请关闭占用接口的厂商工具，然后点重试。",
            Failure.Unsupported => "尚无匹配的电量接口。未对未知 USB 设备发送查询。",
            Failure.Disconnected => "连接断开，缓存仅供参考。重新连接后将自动检查。",
            Failure.InvalidReport or Failure.Pending => "新读数未通过检查，保留上次结果，等待再次确认。",
            Failure.Timeout => "设备可能正在休眠。可在唤醒后重试。",
            _ when Current?.Source == Origin.Windows => "Windows 未提供测量时刻。显示首次观察到这一读数的时间。",
            _ when card.Device.Link == LinkKind.Receiver => "接收器已识别。鼠标的具体型号需单独确认。",
            _ => "仅读取状态。硬件配置请使用官方工具。"
        };

    public static string PartName(string part, BatteryPosition position = BatteryPosition.Unspecified,
        DeviceKind kind = DeviceKind.Other) => position switch
    {
        BatteryPosition.Left => kind == DeviceKind.Headset ? "左耳" : "左侧电池",
        BatteryPosition.Right => kind == DeviceKind.Headset ? "右耳" : "右侧电池",
        BatteryPosition.Main => "主电池",
        _ => DefaultPartName(part)
    };

    private static string DefaultPartName(string part) => part switch
    {
        Cell.Main => "电池", "left" => "左耳", "right" => "右耳", "case" => "充电盒",
        _ when part.StartsWith("bas-", StringComparison.Ordinal) => "电池 " + part[4..],
        _ => part
    };

    public string Features
    {
        get
        {
            if (card.Active.Features is not { } data) return "";
            static bool Valid(string? text) => !string.IsNullOrWhiteSpace(text) && text.Length <= 64 && !text.Any(char.IsControl);
            List<string> values = [];
            if (Valid(data.Firmware)) values.Add($"固件 {data.Firmware}");
            if (data.Dpi is > 0 and <= 1000000) values.Add($"{data.Dpi} DPI");
            if (data.ConfiguredRateHz is > 0 and <= 64000) values.Add($"设置回报率 {data.ConfiguredRateHz} Hz");
            if (Valid(data.KeyboardMode)) values.Add($"键盘模式 {data.KeyboardMode}");
            if (Valid(data.NoiseControl)) values.Add($"降噪 {data.NoiseControl}");
            return string.Join("  ·  ", values);
        }
    }
    public bool CanReadFirmware => Online && card.Active.Capabilities.HasFlag(Capability.Firmware);
    public bool HasFeatures => Features.Length > 0;

    public string CellDetails => string.Join("   ", card.Active.Last.Select(x =>
        $"{PartName(x.Value.Part, x.Value.Position, card.Device.Kind)}  {(card.Active.Current.Contains(x) ? "" : "上次 ")}{FormatValue(x.Value)} · {Age(x.EvidenceAt)}"));
    public bool ManyParts => card.Active.Last.Count > 1;
    public string ToolLabel => Windows.Shell.WindowsIntegration.OfficialLabel(card.Device.Vendor);

    private string Age(DateTimeOffset? at)
    {
        if (at is null) return "时间未知";
        var age = now - at.Value;
        if (age < TimeSpan.Zero) return "时间异常";
        if (age.TotalMinutes < 1) return "刚刚";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes} 分钟前";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours} 小时前";
        return $"{(int)age.TotalDays} 天前";
    }

    public string Glyph => card.Device.Kind switch
    {
        DeviceKind.Mouse => "M12 2 C7.2 2 5 5 5 10 L5 14 C5 19.2 8 22 12 22 C16 22 19 19.2 19 14 L19 10 C19 5 16.8 2 12 2 Z M5 10 H19 M12 2 V10 M12 5 V7",
        DeviceKind.Keyboard => "M3 5 H21 Q23 5 23 7 V17 Q23 19 21 19 H3 Q1 19 1 17 V7 Q1 5 3 5 Z M5 9 H5.5 M9 9 H9.5 M13 9 H13.5 M17 9 H18 M5 12 H5.5 M9 12 H9.5 M13 12 H13.5 M17 12 H18 M8 15 H16",
        DeviceKind.Headset => "M3 15 V11 A9 9 0 0 1 21 11 V15 M5 12 H7 Q8 12 8 14 V19 Q8 21 6 21 H5 Q3 21 3 19 V14 Q3 12 5 12 Z M19 12 H17 Q16 12 16 14 V19 Q16 21 18 21 H19 Q21 21 21 19 V14 Q21 12 19 12 Z",
        _ => "M7 10 H17 V19 Q17 22 14 22 H10 Q7 22 7 19 Z M9 10 V2 H15 V10 M10 5 V6 M14 5 V6 M10 15 H14"
    };
}
