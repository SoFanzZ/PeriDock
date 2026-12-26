using System.ComponentModel;
using System.Globalization;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.ViewModels;

public sealed record ReleasedInterface(string ChannelId, string Caption);

public sealed record BatteryTile(HeadsetLevel Level)
{
    public string Name => DeviceRow.PartName("", Level.Position, DeviceKind.Headset);
    public string Value => $"{Level.Percent}%";
    public string Charge => Level.Charge == ChargeState.Unknown ? "充电未知" : DeviceRow.ChargeName(Level.Charge);
    public bool Charging => Level.Charge == ChargeState.Charging;
    public bool IsLow => Level.Low;
    public bool IsCritical => Level.Critical;
    public bool HasReading => Level.Percent is >= 0 and <= 100;
    public static IReadOnlyList<BatteryTile> Create(HeadsetLevels? parts)
    {
        if (parts == null) return [];
        List<BatteryTile> result = new(3);
        if (parts.Left is { } left) result.Add(new(left));
        if (parts.Right is { } right) result.Add(new(right));
        if (parts.Case is { } box) result.Add(new(box));
        return result;
    }
}

public sealed class DeviceRow : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs AllProperties = new(string.Empty);
    private DeviceCard card;
    private DateTimeOffset now;
    private RecordedCell? minimum;
    private string? driverHost;
    public event PropertyChangedEventHandler? PropertyChanged;

    public DeviceRow(DeviceCard card, DateTimeOffset now)
    {
        this.card = card;
        Update(card, now);
    }

    internal void Update(DeviceCard value, DateTimeOffset at)
    {
        if (PropertyChanged is { } notify && Rename == null && SamplesOnly(card, value))
        {
            UpdateSamples(value, at, notify);
            return;
        }
        var priorDriver = DriverUrl;
        card = value;
        if (priorDriver != DriverUrl || driverHost == null)
            driverHost = DriverAddress.TryParse(DriverUrl, out var address) ? address.Host : null;
        now = at;
        minimum = Online ? card.Active.Current.MinBy(x => x.Value.Percent ?? 101) : null;
        var headset = HeadsetLevels.From(card);
        Parts = BatteryTile.Create(headset);
        MinimumPart = HeadsetName(headset?.PositionOf(minimum?.Value) ?? BatteryPosition.Unspecified);
        IsLow = card.IsLow;
        IsCritical = card.IsCritical;
        if (Rename == null) PropertyChanged?.Invoke(this, AllProperties);
        else
        {
            // A blanket reset recreates the WPF editor. Only the lowest-battery badge uses this row meanwhile.
            PropertyChanged?.Invoke(this, new(nameof(Value)));
            PropertyChanged?.Invoke(this, new(nameof(IsLow)));
            PropertyChanged?.Invoke(this, new(nameof(IsCritical)));
        }
    }

    // A blanket reset makes WPF rebuild bindings, including the device card template.
    // Take the short path only for one unchanged route. Changes to the hardware, labels,
    // options, measurement source, charge state or battery layout get a full refresh.
    private static bool SamplesOnly(DeviceCard prior, DeviceCard next)
    {
        if (prior.Channels.Count != 1 || next.Channels.Count != 1 ||
            prior.Channels[0] != prior.Active || next.Channels[0] != next.Active) return false;
        var before = prior.Active;
        var after = next.Active;
        if (prior with { Active = after, Channels = next.Channels, NoticeBattery = next.NoticeBattery,
                LastNotice = next.LastNotice } != next ||
            before with { Last = after.Last, Current = after.Current } != after) return false;
        if (before.Current.SequenceEqual(after.Current)) return before.Last.SequenceEqual(after.Last);
        return before.Current is [{ Value: { Percent: not null } first, EvidenceAt: not null }] &&
            after.Current is [{ Value: { Percent: not null } second, EvidenceAt: not null }] &&
            first with { Percent = second.Percent, ReadAt = second.ReadAt, SampledAt = second.SampledAt } == second;
    }

    private void UpdateSamples(DeviceCard value, DateTimeOffset at, PropertyChangedEventHandler notify)
    {
        bool snoozeChanged = (card.Options.SnoozeUntil > now) != (value.Options.SnoozeUntil > at);
        bool successChanged = card.Active.LastSuccess != value.Active.LastSuccess ||
            (card.Active.LastSuccess > now) != (value.Active.LastSuccess > at);
        bool noticeChanged = card.LastNotice != value.LastNotice || card.NoticeBattery != value.NoticeBattery;
        int? oldPercent = Percent;
        bool low = IsLow, critical = IsCritical;
        card = value;
        now = at;
        if (minimum != null && card.Active.Current.Count == 1) minimum = card.Active.Current[0];
        IsLow = card.IsLow;
        IsCritical = card.IsCritical;
        if (oldPercent != Percent && HasParts) Parts = BatteryTile.Create(HeadsetLevels.From(card));
        void Changed(string property) => notify(this, new(property));
        Changed(nameof(Card));
        if (minimum != null)
        {
            Changed(nameof(Detail));
            Changed(nameof(CellDetails));
            Changed(nameof(ChannelDetails));
        }
        if (successChanged) Changed(nameof(LastSuccess));
        if (noticeChanged || snoozeChanged)
        {
            Changed(nameof(ReminderNote));
            Changed(nameof(ShowReminderNote));
        }
        if (oldPercent == Percent) return;
        if (HasParts) Changed(nameof(Parts));
        if (low != IsLow) Changed(nameof(IsLow));
        if (critical != IsCritical) Changed(nameof(IsCritical));
        Changed(nameof(Percent));
        Changed(nameof(BarValue));
        Changed(nameof(Value));
        Changed(nameof(TaskbarValue));
        Changed(nameof(Status));
        Changed(nameof(AccessibleName));
    }

    public DeviceCard Card => card;
    public string Id => card.Id;
    public string Title => card.Title;
    public DeviceRename? Rename
    {
        get;
        internal set
        {
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(Rename)));
        }
    }
    public string SystemName => card.Device.Name;
    public int? Percent => minimum?.Value.Percent;
    public IReadOnlyList<BatteryTile> Parts { get; private set; } = [];
    public string MinimumPart { get; private set; } = "";
    public bool HasParts => Parts.Count > 0;
    public bool ShowProgress => Percent != null && !HasParts;
    public bool SingleReading => HasReading && !HasParts;
    public int BarValue => Percent ?? 0;
    public bool Hidden => card.Options.Hidden;
    internal Action<string, bool>? TaskbarRequested { get; init; }
    internal Action<string, int?>? TaskbarColorRequested { get; init; }
    public int? TaskbarColor
    {
        get => card.Options.TaskbarColor;
        set
        {
            if (value != TaskbarColor && value is not (< 0 or > 0xFFFFFF))
                TaskbarColorRequested?.Invoke(Id, value);
        }
    }
    public bool ShowOnTaskbar
    {
        get => card.Options.ShowOnTaskbar;
        set => TaskbarRequested?.Invoke(Id, value);
    }
    public bool CanMoveEarlier { get; private set; }
    public bool CanMoveLater { get; private set; }

    internal void SetTaskbarMoves(bool earlier, bool later)
    {
        if (CanMoveEarlier != earlier)
        {
            CanMoveEarlier = earlier;
            PropertyChanged?.Invoke(this, new(nameof(CanMoveEarlier)));
        }
        if (CanMoveLater != later)
        {
            CanMoveLater = later;
            PropertyChanged?.Invoke(this, new(nameof(CanMoveLater)));
        }
    }

    public string TaskbarValue => Hidden ? "已隐藏" :
        Online && card.Active.Error == Failure.None && Percent != null && minimum?.EvidenceAt != null ? Value : Status;
    public bool Paused => card.Paused;
    public bool Pinned => card.Pinned;
    public string PauseText => card.Options.Paused ? "恢复监控" : "暂停监控";
    public string HideText => Hidden ? "取消隐藏" : "隐藏设备";
    public string PinText => Pinned ? "取消固定" : "固定托盘提示";
    public bool Preview => card.Device.PreviewProtocol;
    public string PreviewAction => card.Active.PreviewEnabled ? "停用试验协议" : "本次连接启用试验协议";
    public bool ShowCharge => !HasParts && Current != null && Current.Charge != ChargeState.Charging;
    public string CompactCharge => Current?.Charge == ChargeState.Unknown ? "充电未知" : Charge;
    public bool Online => card.Online;
    public bool HasReading => Current != null;
    public bool IsLow { get; private set; }
    public bool IsCritical { get; private set; }
    public bool Combined => card.CanSplit;
    public bool HasUsbMetadata => card.Channels.Any(c => c.Device.Interfaces is { Count: > 0 });
    public bool HasReleasedChannel => card.Channels.Any(c => c.BusReleased);
    public IEnumerable<ReleasedInterface> ReleasedInterfaces => card.Channels.Where(c => c.BusReleased)
        .DistinctBy(c => c.Device.BusId).Select(c => new ReleasedInterface(c.Device.Id,
            $"恢复 {LinkName(c.Device.Link)} · {c.Device.Label ?? c.Device.Name}"));
    public string ChannelDetails
    {
        get
        {
            var lines = card.Channels.Select(c =>
            {
                var state = c.BusReleased ? "已让出接口" : c.Paused ? "已暂停" :
                    c.State == LinkState.Offline || c.Error == Failure.Disconnected ? "未连接" :
                    c.State != LinkState.Online ? FailureText(c.Error) :
                    c.Percent is int n ? $"{n}%  ·  {Age(c.LastSuccess)}" :
                    c.Stale ? "已过期" : FailureText(c.Error);
                return $"{LinkName(c.Device.Link)}  ·  {state}";
            });
            if (card.UndiscoveredChannels > 0) lines = lines.Append($"另有 {card.UndiscoveredChannels} 条已关联的连接暂未发现。");
            return string.Join(Environment.NewLine, lines);
        }
    }
    public string Value => Online ? FormatValue(Current) : "";
    public string Link => LinkName(card.Device.Link);
    public string Kind => card.Device.Kind switch
    {
        DeviceKind.Mouse => "鼠标", DeviceKind.Keyboard => "键盘", DeviceKind.Headset => "耳机",
        DeviceKind.Receiver => "接收器", _ => "设备"
    };

    public static string LinkName(LinkKind link) => link switch
    {
        LinkKind.Bluetooth or LinkKind.BluetoothLE => "蓝牙",
        LinkKind.Receiver => "2.4G", LinkKind.Cable => "有线",
        LinkKind.NearLink => "星闪", LinkKind.Usb => "USB", _ => "未知"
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

    internal static string ChargeName(ChargeState charge) => charge switch
    {
        ChargeState.Charging => "充电中", ChargeState.NotCharging => "未充电",
        ChargeState.Discharging => "放电中", ChargeState.Full => "已充满", _ => "充电状态未知"
    };

    private Cell? Current => minimum?.Value;

    public string Status => !card.Options.Paused && card.Active.BusReleased ? "已让出接口" : Paused ? "已暂停" :
        card.Active.Error == Failure.Unsupported ? FailureText(Failure.Unsupported) :
        card.Active.State == LinkState.Offline ? "未连接" : card.Active.Stale ? "读数已过期" :
        card.Active.Error != Failure.None ? FailureText(card.Active.Error) :
        !Online ? "状态未知" : MinimumPart.Length > 0 ? MinimumPart + (Current?.Charge == ChargeState.Charging
            ? "充电中" : IsCritical ? "电量紧急" : IsLow ? "偏低" : Parts.Count == 1 ? "在线" : "最低") :
        Current?.Charge == ChargeState.Charging ? "充电中" :
        IsCritical ? "电量紧急" : IsLow ? "电量偏低" : "已连接";

    public string AccessibleName => $"{Title}，{Kind}，{Link}" + (HasReading ? $"，{Value}" : "") + $"，{Status}" +
        (HasParts ? "，" + string.Join("，", Parts.Select(p => $"{p.Name} {p.Value} {p.Charge}")) :
            ShowCharge ? $"，{Charge}" : "") + (Pinned ? "，已固定托盘提示" : "") + (Hidden ? "，已隐藏" : "");

    public string Detail => minimum is { } sample ? $"{Link} · {Age(sample.EvidenceAt)}" : Link;
    public string Charge => Current is { } value ? ChargeName(value.Charge) : "";
    public string Power => !HasReading ? "" : Current?.Power switch
    {
        PowerSource.External => "外接电源", PowerSource.Battery => "电池供电", _ => "供电来源未知"
    };
    public string LastSuccess => !Online ? "" : card.Active.LastSuccess is not { } date ? "暂无记录" : date > now ? "时间异常" :
        date.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    public string Source => Current is { } c ? SourceName(c.Source) : "";

    internal NotificationBlock Block
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new(nameof(NotificationWarning)));
            PropertyChanged?.Invoke(this, new(nameof(NotificationsBlocked)));
            PropertyChanged?.Invoke(this, new(nameof(CanOpenNotificationSettings)));
            PropertyChanged?.Invoke(this, new(nameof(ReminderNote)));
        }
    }

    public bool NotificationsBlocked => Block != NotificationBlock.None;
    public bool CanOpenNotificationSettings => Block == NotificationBlock.User;
    public string NotificationWarning => Block switch
    {
        NotificationBlock.User => "Windows 通知已关闭",
        NotificationBlock.Policy => "系统策略已禁用通知",
        _ => ""
    };

    public string ReminderNote
    {
        get
        {
            if (!Online || card.Active.Error != Failure.None || card.Active.BusReleased ||
                card.NoticeBattery is not { } battery) return "";
            string reason = Alerts.Explain(battery, card.Options, card.LastNotice, now) switch
            {
                LowNotice.Muted => "此设备已静音，仅显示低电标记。",
                LowNotice.Snoozed => $"已暂缓提醒，将在 {card.Options.SnoozeUntil?.ToLocalTime():HH:mm} 后复查。",
                LowNotice.ChargeUnknown => "未报告充电状态，仅显示低电标记。",
                LowNotice.Powered => "充电中或已充满，暂停低电提醒。",
                LowNotice.Pending or LowNotice.AlreadySent when NotificationsBlocked =>
                    $"{NotificationWarning}，仅显示低电标记。",
                LowNotice.AlreadySent => "本轮已请求 Windows 显示低电提醒。",
                LowNotice.Pending => "低电提醒待发送。全屏、勿扰或已有通知时会稍后复查。",
                _ => ""
            };
            string part = HasParts ? HeadsetName(battery.Position) : "";
            return reason.Length == 0 || part.Length == 0 ? reason : $"{part} · {reason}";
        }
    }
    public bool ShowReminderNote => ReminderNote.Length > 0;
    public string Explanation => !card.Options.Paused && card.Active.BusReleased ?
        "这个接口已交给官方工具，监控暂时停止。" :
        Paused ? "已停止主动读取和低电提醒。恢复后会重新检查连接。" :
        card.Active.State == LinkState.Offline || card.Active.Error == Failure.Disconnected ?
            "设备未连接。唤醒或重新连接后会自动检查。" :
        card.Active.Stale ? "现有读数已超时，暂不参与最低电量和提醒。" : card.Active.Error switch
        {
            Failure.Cached => "设备已连接，Windows 返回的数值仍与离线缓存相同。等待系统更新，暂不参与最低电量和提醒。",
            Failure.PreviewDisabled => "此协议仅通过报文回放。请先核对型号与连接方式，启用后只查询状态。拔出、锁屏或暂停全部监控后需重新启用。",
            Failure.AccessDenied => "请检查蓝牙授权和设备访问权限。其他设备仍会更新。",
            Failure.Busy => "请关闭占用接口的厂商工具，然后点重试。",
            Failure.Unsupported => "尚无匹配的电量接口。未对未知 USB 设备发送查询。",
            Failure.InvalidReport or Failure.Pending => "新读数未通过检查，保留上次结果，等待再次确认。",
            Failure.Timeout => "设备可能正在休眠。可在唤醒后重试。",
            Failure.Unavailable => "尚未收到新的电量，连接恢复后将自动重试。",
            Failure.SystemError => "系统读取异常。请检查连接，稍后重试或查看诊断。",
            _ when Current?.Source == Origin.Windows => "Windows 未提供测量时刻。显示首次观察到这一读数的时间。",
            _ when card.Device.Link == LinkKind.Receiver => "接收器已识别。鼠标的具体型号需单独确认。",
            _ => "仅读取状态。硬件配置请使用官方工具。"
        };

    internal static string HeadsetName(BatteryPosition position) =>
        position is BatteryPosition.Left or BatteryPosition.Right or BatteryPosition.Case
            ? PartName("", position, DeviceKind.Headset) : "";

    public static string PartName(string part, BatteryPosition position = BatteryPosition.Unspecified,
        DeviceKind kind = DeviceKind.Other) => position switch
    {
        BatteryPosition.Left => kind == DeviceKind.Headset ? "左耳" : "左侧电池",
        BatteryPosition.Right => kind == DeviceKind.Headset ? "右耳" : "右侧电池",
        BatteryPosition.Case => "充电盒",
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

    public string CellDetails => !HasReading ? "" : string.Join("   ", card.Active.Current.Select(x =>
        $"{PartName(x.Value.Part, x.Value.Position, card.Device.Kind)}  {FormatValue(x.Value)} · {Age(x.EvidenceAt)}"));
    public bool ManyParts => HasReading && card.Active.Current.Count > 1 && Parts.Count < card.Active.Current.Count;
    public string ToolLabel => Windows.Shell.WindowsIntegration.OfficialLabel(card.Device.Vendor);
    public string? DefaultDriver => Windows.Shell.WindowsIntegration.DefaultDriverUrl(card.Device.Vendor);
    public bool ShowOtherTool => DefaultDriver == null &&
        (card.Device.Vendor == Vendor.Huawei || card.Device.Link is LinkKind.Bluetooth or LinkKind.BluetoothLE);
    public string? DriverUrl => card.Options.DriverUrl ?? DefaultDriver;
    public bool HasDriver => driverHost != null;
    public string CardAction => HasReleasedChannel ? "恢复" : "驱动";
    public string DriverGlyph => HasReleasedChannel ? "M1,1 V4 H4 M1,4 A3.8,3.8 0 1 1 2,7" :
        HasDriver ? "M1,8 L8,1 M2,1 H8 V7" : "M1,4.5 H8 M4.5,1 V8";
    public string DriverHint => HasReleasedChannel ? "关闭网页驱动后恢复监控。共用此接口的设备将一起恢复，已暂停的设备除外。" :
        HasDriver ? $"用默认浏览器打开 {Title} 的网页驱动 · {driverHost}"
        : $"设置 {Title} 的网页驱动地址";
    public string DriverPlaceholder => DefaultDriver ?? "https://";
    public string DriverNote => DefaultDriver == null ? "填入网址后点“保存设置”，清空可移除链接。" : "可自定义网址，清空并保存可恢复内置网址。";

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

    public string Glyph => GlyphFor(card.Device.Kind);
    internal static string GlyphFor(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => "M12 2 C7.7 2 5 5.1 5 9.5 V14.5 C5 18.9 7.7 22 12 22 C16.3 22 19 18.9 19 14.5 V9.5 C19 5.1 16.3 2 12 2 Z M5 10 H19 M12 2 V10",
        DeviceKind.Keyboard => "M4 4.5 H20 Q23 4.5 23 7.5 V16.5 Q23 19.5 20 19.5 H4 Q1 19.5 1 16.5 V7.5 Q1 4.5 4 4.5 Z M5 8.5 H5.5 M9.5 8.5 H10 M14 8.5 H14.5 M18.5 8.5 H19 M5 12 H5.5 M9.5 12 H10 M14 12 H14.5 M18.5 12 H19 M8 15.5 H16",
        DeviceKind.Headset => "M3 15 V11 A9 9 0 0 1 21 11 V15 M5 12 H7 Q8 12 8 14 V19 Q8 21 6 21 H5 Q3 21 3 19 V14 Q3 12 5 12 Z M19 12 H17 Q16 12 16 14 V19 Q16 21 18 21 H19 Q21 21 21 19 V14 Q21 12 19 12 Z",
        _ => "M7 10 H17 V19 Q17 22 14 22 H10 Q7 22 7 19 Z M9 10 V2 H15 V10 M10 5 V6 M14 5 V6 M10 15 H14"
    };
}
