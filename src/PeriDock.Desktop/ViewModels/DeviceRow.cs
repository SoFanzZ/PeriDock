using System.ComponentModel;
using System.Globalization;
using PeriDock.Application;
using PeriDock.Application.Services;
using PeriDock.Core;
using PeriDock.Desktop.Shell;
using PeriDock.Windows;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.ViewModels;

public sealed record ReleasedInterface(string ChannelId, string Caption, DriverStamp Stamp);
public sealed record DriverInterface(string ChannelId, string Caption, DriverStamp Stamp);
public sealed record ReceiverSlotChoice(string Caption, PreviewIntent Action)
{
    public bool Active => !Action.Enable;
}

public sealed record BatteryTile(HeadsetLevel Level)
{
    public string Name => DeviceRow.PartName("", Level.Position, DeviceKind.Headset);
    public string ShortName => Level.Position == BatteryPosition.Case ? "盒" : Name[..1];
    public string Value => $"{Level.Percent}%";
    public string Charge => Level.Charge == ChargeState.Unknown ? "充电未知" : DeviceRow.ChargeName(Level.Charge);
    public bool Charging => Level.Charge == ChargeState.Charging;
    public bool Full => Level.Charge == ChargeState.Full;
    public bool IsLow => Level.Low && !Charging && !Full;
    public bool IsCritical => Level.Critical && !Charging && !Full;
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

public sealed partial class DeviceRow : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs AllProperties = new(string.Empty);
    private DeviceCard card;
    private DateTimeOffset now;
    private RecordedCell? minimum;
    private CardEstimate? remaining;
    private string? driverHost;
    public event PropertyChangedEventHandler? PropertyChanged;

    public DeviceRow(DeviceCard card, DateTimeOffset now, BatteryHistory? history = null)
    {
        this.card = card;
        Update(card, now, history);
    }

    // True when consumers of the whole row must rebind its controls.
    internal bool Update(DeviceCard value, DateTimeOffset at, BatteryHistory? history = null)
    {
        if (PropertyChanged is { } notify && Rename == null && SamplesOnly(card, value))
        {
            UpdateSamples(value, at, history, notify);
            return false;
        }
        var priorDriver = DriverUrl;
        card = value;
        if (priorDriver != DriverUrl || driverHost == null)
            driverHost = DriverAddress.TryParse(DriverUrl, out var address) ? address.Host : null;
        now = at;
        minimum = ShowValue ? card.Active.DisplayReading : null;
        var headset = HeadsetLevels.From(card);
        Parts = BatteryTile.Create(headset);
        MinimumPart = HeadsetName(headset?.PositionOf(minimum?.Value) ?? BatteryPosition.Unspecified);
        remaining = Trend.ForCard(history, card, now);
        if (Rename == null) PropertyChanged?.Invoke(this, AllProperties);
        else
        {
            // A blanket reset recreates the WPF editor. Only the lowest-battery badge uses this row meanwhile.
            PropertyChanged?.Invoke(this, new(nameof(Value)));
            PropertyChanged?.Invoke(this, new(nameof(IsLow)));
            PropertyChanged?.Invoke(this, new(nameof(IsCritical)));
        }
        return true;
    }

    // A blanket reset makes WPF rebuild bindings, including the device card template.
    // Snapshots recreate the lists for bound devices. Compare them by content and
    // allow only active sample changes. Any other channel change needs a full refresh.
    private static bool SamplesOnly(DeviceCard prior, DeviceCard next)
    {
        if (ReferenceEquals(prior, next)) return true;
        if (prior.Channels.Count == 0 || prior.Channels.Count != next.Channels.Count ||
            prior.Channels[0] != prior.Active || next.Channels[0] != next.Active ||
            !prior.BoundConnections.SequenceEqual(next.BoundConnections) ||
            !prior.MissingLinks.SequenceEqual(next.MissingLinks)) return false;
        var before = prior.Active;
        var after = next.Active;
        if (prior with { Active = after, Channels = next.Channels, BoundConnections = next.BoundConnections,
                MissingLinks = next.MissingLinks, NoticeBattery = next.NoticeBattery, LastNotice = next.LastNotice } != next ||
            !SameChannelState(before, after)) return false;
        for (int i = 1; i < prior.Channels.Count; i++)
        {
            var peer = prior.Channels[i];
            var updated = next.Channels[i];
            if (!SameChannelState(peer, updated) ||
                !peer.Current.SequenceEqual(updated.Current) || !peer.Last.SequenceEqual(updated.Last)) return false;
        }
        if (before.Current.SequenceEqual(after.Current)) return before.Last.SequenceEqual(after.Last);
        return before.Current is [{ Value: { Percent: not null, IsValid: true } first, EvidenceAt: not null }] &&
            after.Current is [{ Value: { Percent: not null, IsValid: true } second, EvidenceAt: not null }] &&
            first with { Percent = second.Percent, ReadAt = second.ReadAt, SampledAt = second.SampledAt } == second;
    }

    internal static bool SameChannelState(ChannelView before, ChannelView after)
    {
        if (ReferenceEquals(before, after)) return true;
        // Every HID scan can return a new array of immutable descriptors. Compare
        // their contents, including the opaque handle key, without weakening the
        // monitor's replacement or authorization checks.
        if (before.Device != after.Device &&
            (before.Device.Interfaces is not { } previous || after.Device.Interfaces is not { } current ||
             !previous.SequenceEqual(current) || before.Device with { Interfaces = current } != after.Device)) return false;
        return before with { Device = after.Device, Last = after.Last, Current = after.Current } == after;
    }

    private void UpdateSamples(DeviceCard value, DateTimeOffset at, BatteryHistory? history, PropertyChangedEventHandler notify)
    {
        bool snoozeChanged = (card.Options.SnoozeUntil > now) != (value.Options.SnoozeUntil > at);
        var oldSuccess = DisplayedSampleTime;
        var previousTime = now;
        bool wasFuture = oldSuccess > now;
        bool cardChanged = !ReferenceEquals(card, value);
        bool noticeChanged = card.LastNotice != value.LastNotice || card.NoticeBattery != value.NoticeBattery;
        int? oldPercent = Percent;
        bool low = IsLow, critical = IsCritical;
        card = value;
        now = at;
        if (minimum != null && card.Active.Current.Count == 1) minimum = card.Active.DisplayReading;
        if (oldPercent != Percent && HasParts) Parts = BatteryTile.Create(HeadsetLevels.From(card));
        RefreshEstimate(history, percentChanged: oldPercent != Percent);
        void Changed(string property) => notify(this, new(property));
        if (cardChanged) Changed(nameof(Card));
        var newSuccess = DisplayedSampleTime;
        bool ageChanged = minimum != null && AgeBucket(previousTime, oldSuccess) != AgeBucket(at, newSuccess);
        if (ageChanged)
        {
            Changed(nameof(Detail));
            Changed(nameof(CardDetail));
            Changed(nameof(CardHelp));
        }
        bool detailsChanged = ageChanged || oldPercent != Percent;
        if (detailsChanged || card.Active.Current.Count > 1 && OtherAgesChanged(card.Active, previousTime, at))
            Changed(nameof(CellDetails));
        if (!detailsChanged)
            for (int i = 1; i < card.Channels.Count; i++)
            {
                if (!OtherAgesChanged(card.Channels[i], previousTime, at)) continue;
                detailsChanged = true;
                break;
            }
        if (detailsChanged) Changed(nameof(ChannelDetails));
        if (oldSuccess != newSuccess || wasFuture != (newSuccess > at)) Changed(nameof(LastSuccess));
        if (noticeChanged || snoozeChanged)
        {
            Changed(nameof(ReminderNote));
            Changed(nameof(ShowReminderNote));
        }
        if (snoozeChanged)
        {
            Changed(nameof(Snoozed));
            Changed(nameof(SnoozeAction));
            Changed(nameof(SnoozeLabel));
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
    public IReadOnlyList<ConnectionCheck> ConnectionChecks => ConnectionCheck.For(card);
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
    public string RuntimeEstimate => remaining is { } time ? $"{MinimumPart}{time.Label}" : "";
    public string EstimateHint => remaining switch
    {
        { UntilFull: true } => "根据本次充电的近期变化估算，临近充满时速度可能放慢。",
        { } time when time.Minimum != time.Maximum => "根据近 7 天内多段独立放电记录估算，实际续航会随使用情况变化。",
        _ => "根据近 24 小时内连续放电的实测数据估算，实际续航会随使用情况变化。"
    };
    internal void RefreshEstimate(BatteryHistory? history, bool percentChanged = false)
    {
        var next = Trend.ForCard(history, card, now);
        if (remaining == next) return;
        remaining = next;
        PropertyChanged?.Invoke(this, new(nameof(RuntimeEstimate)));
        PropertyChanged?.Invoke(this, new(nameof(EstimateHint)));
        if (!percentChanged) PropertyChanged?.Invoke(this, new(nameof(AccessibleName)));
    }

    public bool HasParts => Parts.Count > 0;
    public bool ShowProgress => Percent != null && !HasParts;
    public bool SingleReading => HasReading && !HasParts;
    public int BarValue => Percent ?? 0;
    public bool Hidden => card.Options.Hidden;
    internal bool Unadapted => !card.CanSplit && card.Active.Error == Failure.Unsupported &&
        !ConnectedWithoutBattery(card.Active) && card.Device is not { Link: LinkKind.Usb, Kind: DeviceKind.Other };
    public bool CanSelectTaskbar => ShowOnTaskbar || !Hidden && !card.UnnamedUsb &&
        (card.CanSplit || card.Active.Error != Failure.Unsupported || CanInspectEarbuds);
    public string TaskbarHint => CanInspectEarbuds && !HasReading && !Hidden ? "可提前勾选，收到已核实的电量后显示。附近广播预览不会显示在任务栏。" :
        Current?.ChargeOnly == true && !Hidden ? "只显示充电标记，待设备重新报告电量。" :
        NonPercent != null && !Hidden ? "任务栏直接显示档位或电压，不换算百分比。" :
        CanSelectTaskbar ? "勾选即生效。隐藏或暂停后收起，断联后清空电量。" :
        Hidden ? "取消隐藏后可选择在任务栏显示。" : "此连接无法提供电量。可先绑定同一设备能读取电量的连接。";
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
    internal void RestoreAppearance()
    {
        PropertyChanged?.Invoke(this, new(nameof(ShowOnTaskbar)));
        PropertyChanged?.Invoke(this, new(nameof(TaskbarColor)));
    }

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

    private string? NonPercent => Online && card.Active.Error == Failure.None && minimum is
        { EvidenceAt: not null, Value: { Percent: null, IsValid: true } sample }
        ? sample.ChargeOnly ? "充电中" : sample.Tier != null ? "仅档位" : "仅电压" : null;
    public string TaskbarValue => Hidden ? "已隐藏" : NonPercent ??
        (Online && card.Active.Error == Failure.None && Percent != null && minimum?.EvidenceAt != null ? Value : Status);
    public bool Paused => card.Paused;
    public bool Pinned => card.Pinned;
    public string PauseText => card.Options.Paused ? "恢复监控" : "暂停监控";
    public bool DischargeQuieted => card.Options.QuietDischarge != null;
    public bool CanQuietDischarge => DischargeQuieted || DischargeQuiet.CanBegin(card);
    public string QuietAction => DischargeQuieted ? "resume-discharge" : "quiet-discharge";
    public string QuietLabel => DischargeQuieted ? "取消本轮静音" : "本轮低电静音";
    public string QuietHint => DischargeQuieted ? "本轮已暂停低电和紧急提醒。确认充电或电量回升后恢复，也可手动取消。" :
        CanQuietDischarge ? "本轮不再弹出低电和紧急提醒，保留低电标记与充电目标提醒。" :
        "需要未在充电的有效百分比。已长期静音的设备无需重复设置。";
    public bool Snoozed => card.Options.SnoozeUntil > now;
    public string SnoozeLabel => Snoozed ? "恢复提醒" : "稍后提醒 1 小时";
    public string SnoozeAction => Snoozed ? "resume-alerts" : "snooze";
    public bool CanChangeVisibility => Hidden || card.PanelGroup != PanelGroup.Hidden;
    public string HideText => !CanChangeVisibility ? "已自动收起" : Hidden ? "取消隐藏" : "隐藏设备";
    public string VisibilityHint => CanChangeVisibility ? "隐藏只改变分组。要停止查询和提醒，请暂停监控。" :
        "此设备自动归入隐藏分组。绑定其他连接后可一起显示。";
    public string PinText => Pinned ? "取消固定" : "固定托盘提示";
    public bool Preview => card.Device.PreviewProtocol && card.Active.Discovered;
    public bool MultiSlot => Preview && card.Device.ReceiverSlots is >= 2 and <= 6;
    public bool SinglePreview => Preview && !MultiSlot;
    public PreviewIntent PreviewChange => PreviewIntent.From(card);
    public bool CanStartOrStopPreview => Preview && (CanStopReading || !Paused && !card.Active.BusReleased);
    public bool CanRetry => !Paused && card.Active.Discovered && !card.Active.BusReleased && card.Active.Error != Failure.PreviewDisabled &&
        !(card.Active.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered &&
            card.Device.AutomaticTrigger == AutomaticReadTrigger.Activity && card.Active.Error != Failure.AccessDenied &&
            card.Active.ActivityProblem == ActivityIssue.None) &&
        !card.Device.ConflictingUsbIdentity &&
        (!card.Device.PreviewProtocol || card.Active.PreviewEnabled) &&
        !(card.Device.ListenOnly && card.Active.PreviewEnabled && card.Active.Error is Failure.None or Failure.Pending or Failure.Timeout) &&
        !(card.Active.Error == Failure.Unsupported && !card.Device.IsBluetooth && !card.Device.IsSystemGamepad &&
            !card.Active.PreviewEnabled && card.Device.UsbMatch is UsbMatch.IdentificationOnly or UsbMatch.LayoutMismatch or
                UsbMatch.Ambiguous or UsbMatch.Unknown);
    public IReadOnlyList<ReceiverSlotChoice> ReceiverChoices => !MultiSlot ? [] :
        Enumerable.Range(1, card.Device.ReceiverSlots).Select(slot =>
        {
            bool active = (card.Active.EnabledSlots & 1 << (slot - 1)) != 0;
            string label = card.Device.FixedReceiverRoles ? slot == 1 ? "键盘" : "鼠标" : slot.ToString(CultureInfo.InvariantCulture);
            return new ReceiverSlotChoice(active ? $"停用 {label}" : $"试读 {label}", PreviewIntent.From(card, slot));
        }).ToArray();
    public string SlotHint => card.Device.FixedReceiverRoles
        ? "仅查询已配对且型号可识别的通道。设置按通道保存，电量仅在本次试读中显示，不写入历史。"
        : $"本次连接按槽位试读。当前为槽位 {card.Device.Key.Slot}，只选择已配对的位置。";
    public bool Charging => Current?.Charge == ChargeState.Charging;
    public bool Full => Current?.Charge == ChargeState.Full;
    public bool ShowCharge => !HasParts && Current != null && !Charging && !Full;
    public bool Online => card.Online;
    public bool CanInspectEarbuds => Online && !card.Active.BusReleased &&
        card.Device is { IsBluetooth: true, Kind: DeviceKind.Headset, Connection: LinkState.Online };
    public string EarbudTitle => EarbudModels.Name(card.Device.AppleModel) ?? "蓝牙耳机";
    public string EarbudHelp => EarbudModels.IsApple(card.Device)
        ? "将耳机靠近电脑，或打开盒盖。电量以 10% 为一档。"
        : "在电脑旁唤醒耳机或打开盒盖。仅部分耳机广播分耳电量。";
    public bool Unconfirmed => !Online && card.Active is { State: not LinkState.Offline, Error: not Failure.Disconnected };
    public string TrialStopped => card.Active is { Discovered: true, PreviewEnabled: false, Device.PreviewProtocol: true,
        ReadingMode: not (ReadingMode.Automatic or ReadingMode.Remembered),
        Error: Failure.PreviewDisabled, BusReleased: false, Paused: false } ? card.Active.InterruptedBy switch
    {
        PreviewStop.ScreenLock => "锁屏后本次授权已结束。",
        PreviewStop.Sleep => "电脑睡眠后本次授权已结束。",
        PreviewStop.Pause => "暂停监控后本次授权已结束。",
        PreviewStop.Connection => "设备连接已变化，请重新核对型号。",
        PreviewStop.Watcher => "设备监听中断，原授权已失效。",
        PreviewStop.InvalidReport => "收到异常报告，已停止监听。",
        _ => ""
    } : "";
    public bool HasReading => Current != null;
    // Raw tiers act as visual hints. They never enter the percentage-based alert engine.
    // The numeric minimum still describes its own cell. Another ear may
    // need attention even when that minimum is already on charge.
    public bool IsLow => !Charging && !Full && (card.IsLow || Current?.Tier is BatteryTier.Low or BatteryTier.Empty) ||
        HasParts && Parts.Any(p => p.IsLow);
    public bool IsCritical => !Charging && !Full && (card.IsCritical || Current?.Tier == BatteryTier.Empty) ||
        HasParts && Parts.Any(p => p.IsCritical);
    internal bool AnyCharging => Charging || HasParts && Parts.Any(p => p.Charging);
    public bool Combined => card.CanSplit;
    public bool HasUsbMetadata => card.Channels.Any(c => c.Device.Interfaces is { Count: > 0 });
    public bool ShowUsbChecks => card.Device.Interfaces is { Count: > 0 };
    public DeviceCheck Check => DeviceCheck.For(this);
    internal static bool KnownBlockedReceiver(Endpoint device) => device.Link == LinkKind.Receiver &&
        WindowsPlatform.ReferenceSample(device) == SampleOutcome.Blocked;
    public Node75Guide? IndicatorGuide => Node75Guide.For(card);
    public string UsbCatalogCheck => card.Device.UsbMatch switch
    {
        UsbMatch.IdentificationOnly when IndicatorGuide != null && KnownBlockedReceiver(card.Device) =>
            "同修订接收器实测未返回电量",
        UsbMatch.IdentificationOnly => "仅识别连接，暂无电量协议",
        UsbMatch.LayoutMismatch => "名称、版本或接口规格不符",
        UsbMatch.Ambiguous when card.Device.ConflictingUsbIdentity => "接口身份不一致，已停止查询",
        UsbMatch.Ambiguous => "多个接口符合，已停止查询",
        UsbMatch.Preview when card.Device.UsbProperty == UsbBatteryProperty.Available => "使用系统电量，无需试读",
        UsbMatch.Preview => ReadingLabel(card.Active),
        UsbMatch.VerifiedPath => "已匹配默认协议",
        _ => "未收录此设备的专用协议"
    };
    internal static string? UsbModel(Endpoint endpoint) => HardwareSamples.ProductOf(endpoint);

    public string UsbSystemCheck => card.Device.UsbProperty switch
    {
        UsbBatteryProperty.Available => "已提供",
        UsbBatteryProperty.Missing => "未提供",
        UsbBatteryProperty.Conflicting => "读数不一致或来源不明，已忽略",
        UsbBatteryProperty.Invalid => "读数超出范围，已忽略",
        _ when card.Device.Link == LinkKind.Receiver => "不采用接收器的电量",
        _ => "未采用"
    };
    public string UsbStandardCheck => card.Device.StandardBatteryPreview
        ? card.Device.Method == BatteryMethod.PassiveReport ? "独立电量上报" :
            card.Active.PreviewEnabled || card.Active.ReadingMode != ReadingMode.Manual ? ReadingLabel(card.Active) :
            card.Device.Interfaces?.Any(i => i.BatteryFeature is { IsValid: true, Signals: not BatterySignals.None }) == true
                ? "可试读电量和状态" : "可手动试读"
        : card.Device.Interfaces?.Any(i => i.BatteryFeature is { IsValid: true }) == true
            ? "发现字段，未采用" : "未找到可独立读取的字段";

    internal bool SameDiagnosticScope(DeviceCard next) =>
        card.Id == next.Id && card.Device.Key == next.Device.Key && card.Channels.Count == next.Channels.Count &&
        card.Channels.Zip(next.Channels).All(pair => pair.First.Device.SameHardware(pair.Second.Device));
    public bool HasReleasedChannel => card.Channels.Any(c => c.BusReleased);
    public bool ChooseDriverInterface => card.Channels.Count > 1 && DriverHandoff.Targets(card).Length > 1;
    public bool OpenDriverDirectly => !ChooseDriverInterface;
    public IReadOnlyList<DriverInterface> DriverInterfaces
    {
        get
        {
            if (card.Channels.Count < 2 || DriverHandoff.Targets(card) is not { Length: > 1 } targets) return [];
            var modes = BoundModeRow.For(card);
            return targets.Select(c =>
            {
                var mode = modes.FirstOrDefault(m => m.Id == c.Device.Id);
                return new DriverInterface(c.Device.Id,
                    $"{mode?.Name ?? LinkName(c.Device.Link)} · {mode?.Model ?? c.Device.Label ?? c.Device.Name}", DriverHandoff.Stamp(c));
            }).OrderBy(i => i.Caption, StringComparer.CurrentCulture).ThenBy(i => i.ChannelId, StringComparer.Ordinal).ToArray();
        }
    }
    public IEnumerable<ReleasedInterface> ReleasedInterfaces => card.Channels.Where(c => c.BusReleased)
        .DistinctBy(c => c.Device.BusId).Select(c => new ReleasedInterface(c.Device.Id,
            $"恢复 {LinkName(c.Device.Link)} · {c.Device.Label ?? c.Device.Name}", DriverHandoff.Stamp(c)));
    public string ChannelDetails
    {
        get
        {
            var lines = card.Channels.Select(c =>
            {
                var state = ChannelStatus(c);
                if (state == null && c.DisplayReading is { } sample)
                    state = $"{FormatValue(sample.Value)}  ·  {Age(sample.EvidenceAt)}";
                state ??= "已连接";
                var model = UsbModel(c.Device);
                string link = LinkName(c.Device.Link);
                return model == null ? $"{link}  ·  {state}" : $"{link}  ·  {model}  ·  {state}";
            });
            foreach (var link in card.MissingLinks) lines = lines.Append($"{LinkName(link)}  ·  未连接");
            int missing = card.UndiscoveredChannels - card.MissingLinks.Count;
            if (missing > 0) lines = lines.Append($"另有 {missing} 条已关联的连接暂未发现。");
            return string.Join(Environment.NewLine, lines);
        }
    }
    public bool ShowValue => Online && card.Active.Error != Failure.Unsupported;
    public bool ShowInlineStatus => Online && ConnectedWithoutBattery(card.Active);
    public string Value => ShowValue ? FormatValue(Current) : "";
    public string Link => LinkName(card.Device.Link);
    public string Kind => KindName(card.Device.Kind);
    internal static string KindName(DeviceKind kind) => kind switch
    {
        DeviceKind.Mouse => "鼠标", DeviceKind.Keyboard => "键盘", DeviceKind.Headset => "耳机",
        DeviceKind.Receiver => "接收器", DeviceKind.Gamepad => "手柄", _ => "设备"
    };

    public static string LinkName(LinkKind link) => link switch
    {
        LinkKind.Bluetooth or LinkKind.BluetoothLE => "蓝牙",
        LinkKind.Receiver => "2.4G", LinkKind.Cable or LinkKind.GamepadWired => "有线",
        LinkKind.GamepadWireless => "无线",
        LinkKind.NearLink => "星闪", LinkKind.Usb => "USB", _ => "未知"
    };

    // A receiver alone cannot establish that its peripheral is awake.
    private static bool ConnectedWithoutBattery(ChannelView channel) =>
        channel is { Device.ConfirmsPresence: true, State: LinkState.Online, Error: Failure.Unsupported };

    internal static string UnsupportedStatus(ChannelView channel, bool inModeList = false) =>
        channel.Device.ConflictingUsbIdentity ? "电量归属待确认" :
        ConnectedWithoutBattery(channel) ? "已连接 · 电量不可用" :
        channel.Device is { Link: LinkKind.Receiver, UsbMatch: UsbMatch.IdentificationOnly } ? "仅识别接收器" :
        channel.Device is { Link: LinkKind.Usb, Kind: DeviceKind.Other } ? "无电量数据" :
        inModeList ? "电量暂未适配" : "暂未适配";

    // Null leaves room for a surface-specific description of a healthy online connection.
    internal static string? ChannelStatus(ChannelView channel, bool inModeList = false) => channel switch
    {
        { BusReleased: true } => "已让出接口",
        { Paused: true } => "已暂停",
        { Discovered: false, State: LinkState.Online } => "未连接",
        { ActivityProblem: ActivityIssue.ListenerUnavailable, Current.Count: 0 } => "监听不可用",
        { ActivityProblem: ActivityIssue.SourceUnclear, Current.Count: 0 } => "来源待确认",
        { Error: Failure.Busy, ReadStage: ReadStage.SoftwareConflict } => "软件冲突",
        { Error: Failure.Unsupported, ReadStage: ReadStage.DeviceRejected } => "设备拒绝",
        { Error: Failure.Timeout, ReadStage: ReadStage.Receive } => "回复超时",
        { Error: Failure.Timeout, ReadStage: ReadStage.Echo } => "仅收到回显",
        { Error: Failure.Pending, ActivityCooling: true } => "查询冷却中",
        { Error: Failure.Unsupported } when !inModeList => UnsupportedStatus(channel),
        { State: LinkState.Offline } or { Error: Failure.Disconnected } => "未连接",
        { ReadingMode: ReadingMode.Protected, PreviewEnabled: false } => "异常停用",
        { ReadingMode: ReadingMode.Disabled, PreviewEnabled: false } => ReadingLabel(channel),
        { ReadingMode: ReadingMode.Automatic or ReadingMode.Remembered, PreviewEnabled: false } => "等待读取",
        { Error: Failure.Unsupported } => UnsupportedStatus(channel, inModeList),
        { Error: Failure.PreviewDisabled, Device.ListenOnly: true } => "可监听电量",
        { Error: Failure.PreviewDisabled } => "可试读电量",
        { Device.ListenOnly: true, PreviewEnabled: true, Error: Failure.Pending or Failure.Timeout } => "等待上报",
        { Device.AutomaticTrigger: AutomaticReadTrigger.Activity, ReadingMode: ReadingMode.Automatic or ReadingMode.Remembered,
            PreviewEnabled: true, Error: Failure.Pending } => "等待活动",
        { Device.Link: LinkKind.Receiver, State: LinkState.Unknown or LinkState.NoResponse, Error: Failure.Timeout } => "请唤醒确认",
        { Error: Failure.None, State: LinkState.Unknown, Device.Link: LinkKind.Receiver } => "状态待确认",
        { Error: not Failure.None } => FailureText(channel.Error),
        { WaitingAfterCharge: true } => "等待新电量",
        { WaitingForActivity: true } => "等待活动",
        { Stale: true } => "读数已过期",
        { State: not LinkState.Online } => "等待更新",
        _ => null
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
        Origin.StandardHid => "标准 HID", Origin.BluetoothAdvert => "蓝牙广播", _ => "厂商 HID"
    };

    internal static string FormatValue(Cell? cell) => cell?.ChargeOnly == true ? "充电中" :
        cell?.Steps?.ToString() ?? FormatValue(cell?.Percent, cell?.Tier, cell?.Volts);
    internal static string FormatValue(TaskbarDevice item) => item.WaitingForLink ? "等待" : item.ChargeOnly ? "充电中" :
        item.Steps?.ToString() ?? FormatValue(item.Percent, item.Tier, item.Volts);
    internal static string CompactTier(BatteryTier tier) => tier == BatteryTier.Empty ? "空" : FormatValue(null, tier, null);
    private static string FormatValue(int? percent, BatteryTier? tier, decimal? volts) =>
        percent.HasValue ? $"{percent}%" : tier switch
        {
            BatteryTier.Empty => "耗尽", BatteryTier.Low => "低", BatteryTier.Medium => "中",
            BatteryTier.High => "高", BatteryTier.Full => "满",
            _ when volts is decimal v => $"{v:0.##} V", _ => "--"
        };

    internal static string ChargeName(ChargeState charge) => charge switch
    {
        ChargeState.Charging => "充电中", ChargeState.NotCharging => "未充电",
        ChargeState.Discharging => "放电中", ChargeState.Full => "已充满", _ => "充电状态未知"
    };

    private Cell? Current => minimum?.Value;

    public string Status => card.Options.Paused ? "已暂停" :
        Online && ConnectedWithoutBattery(card.Active) && !card.Device.ConflictingUsbIdentity ? "电量不可用" :
        ChannelStatus(card.Active) ?? ReadingStatus;

    private string ReadingStatus => Current == null ? "等待读数" :
        Current.ChargeOnly ? "未报电量" :
        Charging ? MinimumPart + "充电中" : Full ? MinimumPart + "已充满" :
        Current?.Tier == BatteryTier.Empty ? "电量耗尽" : Current?.Tier == BatteryTier.Low ? "低电档位" :
        MinimumPart.Length > 0 ? MinimumPart + (IsCritical ? "电量紧急" : IsLow ? "偏低" : Parts.Count == 1 ? "在线" : "最低") :
        IsCritical ? "电量紧急" : IsLow ? "电量偏低" : "已连接";

    private string LinkCaption => Online && ConnectedWithoutBattery(card.Active) ? $"{Link} · 已连接" : Link;
    public string AccessibleName => $"{Title}，{Kind}，{LinkCaption}" + (HasReading ? $"，{Value}" : "") + $"，{Status}" +
        (remaining != null ? $"，{RuntimeEstimate}" : "") +
        (HasParts ? "，" + string.Join("，", Parts.Select(p => $"{p.Name} {p.Value} {p.Charge}")) :
            ShowCharge ? $"，{Charge}" : "") + (Pinned ? "，已固定托盘提示" : "") + (Hidden ? "，已隐藏" : "");

    public string Detail => minimum is { } sample ?
        sample.Value.TenPercentSteps
            ? $"{Link} · 约 10% 一档" : $"{Link} · {Age(sample.EvidenceAt)}" : LinkCaption;
    // Keep the right-hand state short. The second line explains what the user
    // can actually do on this connection, without exposing protocol names.
    internal string? CardActionHint
    {
        get
        {
            var c = card.Active;
            if (HasReading || Paused || !c.Discovered) return null;
            if (c.BusReleased) return "关闭驱动后恢复";
            if (c.ActivityProblem == ActivityIssue.ListenerUnavailable) return "点重试恢复监听";
            if (c.ActivityProblem == ActivityIssue.SourceUnclear) return "请核对接收器";
            if (c is { Error: Failure.Busy, ReadStage: ReadStage.SoftwareConflict }) return "请退出其他工具";
            if (c.ActivityCooling && c.Error is Failure.Timeout or Failure.AccessDenied) return "查询冷却中";
            if (c.WaitingForActivity) return c.Device.Kind == DeviceKind.Keyboard ? "轻按 Shift 更新" : "移动鼠标更新";
            if (c.ReceiverReportsOffline) return "接收器仍在";
            if (c.State == LinkState.Offline || c.Error == Failure.Disconnected) return null;
            if (CanInspectEarbuds && c.Error is Failure.Unsupported or Failure.Unavailable or Failure.Pending) return "可查看耳机广播";
            return c.Error switch
            {
                Failure.Busy => "请关闭厂商工具",
                Failure.AccessDenied => c.Device.IsBluetooth ? "请检查蓝牙权限" : "请检查访问权限",
                Failure.PreviewDisabled when c.ReadingMode == ReadingMode.Protected => "请重新核对设备",
                Failure.PreviewDisabled when c.ReadingMode == ReadingMode.Disabled => "可在详情恢复",
                Failure.PreviewDisabled when c.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered => "等待系统就绪",
                Failure.PreviewDisabled when MultiSlot => "请选择配对通道",
                Failure.PreviewDisabled when Preview => "点开详情启用",
                Failure.Timeout or Failure.Pending when c.Device.ListenOnly && c.PreviewEnabled => "唤醒后自动更新",
                Failure.Cached => "等待系统更新",
                Failure.Unsupported when c.Device.UsbMatch == UsbMatch.Ambiguous => "接口归属待确认",
                Failure.Unsupported when c.Device.UsbMatch == UsbMatch.LayoutMismatch => "接口规格不符",
                Failure.Unsupported when c.Device.UsbMatch == UsbMatch.IdentificationOnly &&
                    IndicatorGuide != null && KnownBlockedReceiver(c.Device) => "此版本暂不报电量",
                _ => null
            };
        }
    }
    public string CardHelp => CardActionHint == null ? CardDetail : $"{CardDetail}。{Check.Next}";
    public string CardDetail
    {
        get
        {
            string text = !Online ? $"{Kind} · {Link}" : ShowInlineStatus ? $"{Detail} · {Status}" : Detail;
            if (!Hidden && !Online && card.Active is { Discovered: true, Error: Failure.Unsupported,
                State: LinkState.Unknown, Device.Link: LinkKind.Receiver, Device.UsbMatch: UsbMatch.IdentificationOnly })
                return $"{Link} · {Kind}状态未知";
            if (!Hidden && CardActionHint is { } hint) return $"{Link} · {hint}";
            return Hidden ? text + " · 已隐藏" : card.PanelGroup == PanelGroup.Hidden ? text + " · 自动收起" : text;
        }
    }
    public string Charge => Current is { } value ? ChargeName(value.Charge) : "";
    public string ReadingSummary => !SingleReading ? "" :
        Current?.Power is PowerSource.External or PowerSource.Battery ? $"{Charge} · {Power}" : Charge;
    public bool ShowExplanation => !HasReading || card.Active.Error != Failure.None || card.Active.Stale ||
        card.Active.ActivityProblem != ActivityIssue.None ||
        Current?.Percent == null || Current.Source is Origin.Windows or Origin.BluetoothAdvert || Paused || card.Active.BusReleased;
    public string Power => !HasReading ? "" : Current?.Power switch
    {
        PowerSource.External => "外接电源", PowerSource.Battery => "电池供电", _ => "供电来源未知"
    };
    private DateTimeOffset? DisplayedSampleTime => minimum == null ? card.Active.LastSuccess : minimum.EvidenceAt;
    public string LastSuccess => !Online ? "" : DisplayedSampleTime
        is not { } date ? "暂无记录" : date > now ? "时间异常" :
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

    internal static string SharedMouseHint(Endpoint device) =>
        "请退出 BatteryHub Taskbar 并关闭厂商驱动和网页。" +
        (device.Link is LinkKind.Receiver or LinkKind.NearLink ? "稍后移动鼠标再试。" : "稍后重试。");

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
                LowNotice.QuietDischarge => "本轮低电和紧急提醒已静音。",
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
    internal const string ReceiverOfflineHint = "接收器仍在，外设可能已休眠、关机或超出范围。唤醒或开启外设后会自动检查。";
    public string Explanation => TrialStopped + ExplainStatus();

    internal string? ActivityHint => card.Active.ActivityProblem switch
    {
        ActivityIssue.ListenerUnavailable => "Windows 活动监听暂不可用。稍后会自动重试，也可点“重试”或按 F5。恢复后请使用这台外设。",
        ActivityIssue.SourceUnclear => "无法确认活动来自哪台外设。请核对接收器，重新连接后点“重试”。",
        _ when card.Active.WaitingForActivity => card.Device.Kind == DeviceKind.Keyboard
            ? "上次电量已过期。请在这把键盘上轻按 Shift 键，等待新读数。"
            : "上次电量已过期。请移动这只鼠标，等待新读数。",
        _ => null
    };

    private string ExplainStatus() => !card.Options.Paused && card.Active.BusReleased ?
        "这个接口已交给官方工具，监控暂时停止。" :
        Paused ? "已停止主动读取和低电提醒。恢复后会重新检查连接。" :
        ActivityHint is { } hint ? hint :
        card.Active.ReceiverReportsOffline ? ReceiverOfflineHint :
        card.Active is { Discovered: false, Device.Link: LinkKind.Receiver, State: LinkState.Offline } ?
            "未检测到接收器。请检查 USB 连接。" :
        card.Active.State == LinkState.Offline || card.Active.Error == Failure.Disconnected ?
            "设备未连接。唤醒或重新连接后会自动检查。" :
        ReadAdvice is { } issue ? issue.Next :
        card.Active.WaitingAfterCharge ? "充电已结束，正在等待新的电量读数。旧值不会触发提醒。" :
        card.Active.Stale ? "现有读数已超时，暂不参与最低电量和提醒。" : card.Active.Error switch
        {
            Failure.Cached => "设备已连接，Windows 返回的数值仍与离线缓存相同。等待系统更新，暂不参与最低电量和提醒。",
            Failure.PreviewDisabled when card.Active.ReadingMode is ReadingMode.Automatic or ReadingMode.Remembered =>
                "正在等待 USB 监听就绪，暂不读取电量。",
            Failure.PreviewDisabled or Failure.Unavailable when card.Device is
                { StandardBatteryPreview: true, Method: BatteryMethod.PassiveReport } =>
                "只在短时间内接收独立电量报告，不发送指令。设备未主动上报时，可稍后重试。",
            Failure.PreviewDisabled when card.Device.StandardBatteryPreview && card.Active.CanRememberReading =>
                "只读取独立的标准电池字段，不读取按键或移动数据。",
            Failure.PreviewDisabled when card.Device.StandardBatteryPreview =>
                "设备声明了独立的标准电池字段。可在本次连接中试读，不读取按键或移动数据。拔出、锁屏或暂停全部监控后需重新启用。",
            Failure.PreviewDisabled when card.Device.ListenOnly =>
                "可在本次连接中监听设备主动上报的电量，不发送指令。静止时可能暂时没有读数。",
            Failure.PreviewDisabled when card.Device.PollSensitive && card.Device.Kind == DeviceKind.Keyboard =>
                "此型号查询电量可能延迟休眠。本次启用后，正常读数约每 32 分钟更新，可手动刷新。请先关闭厂商工具。",
            Failure.PreviewDisabled when card.Device.PollSensitive =>
                "此型号频繁查询可能影响连接。本次启用后，12 秒内重复刷新会跳过这台设备。请先关闭厂商工具。",
            Failure.PreviewDisabled when card.Active.CanRememberReading =>
                "先核对型号与连接方式，关闭厂商工具。建议先试读并对照实际电量。",
            Failure.PreviewDisabled => "这条连接仍待实机验证。请先核对型号与连接方式，启用后只查询状态。拔出、锁屏或暂停全部监控后需重新启用。",
            Failure.AccessDenied => card.Device.IsBluetooth ? "请检查蓝牙授权和设备访问权限。其他设备仍会更新。" :
                "请检查设备访问权限或关闭占用接口的工具。其他设备仍会更新。",
            Failure.Busy when card.Device.BatteryProtocol == "DriverCore" => SharedMouseHint(card.Device),
            Failure.Busy when card.Device.AutomaticRead && card.Device.AutomaticTrigger == AutomaticReadTrigger.Activity =>
                card.Device.Kind == DeviceKind.Keyboard ? "已让出接口。退出厂商工具后，稍等片刻再轻按 Shift 键。"
                    : "已让出接口。退出厂商工具后，稍等片刻再移动鼠标即可。",
            Failure.Busy when card.Device.AutomaticRead => "已让出接口。退出厂商工具后会自动重试。",
            Failure.Busy => "请关闭占用接口的厂商工具，然后点重试。",
            Failure.Unsupported when card.Active.ReadStage == ReadStage.InterfacePath =>
                "已识别型号，但状态接口与已知版本不同，未发送查询。可预览适配报告。",
            Failure.Unsupported when card.Active.ReadStage == ReadStage.ReportLayout =>
                "已找到状态接口，电量报告格式未通过核对，未发送查询。可预览适配报告。",
            Failure.Unsupported when card.Device.ConflictingUsbIdentity =>
                "USB 接口的设备信息不一致，已暂停读取。请在“管理设备”中用“查找 USB”核对连接。",
            Failure.Unsupported when card.Device.UsbMatch == UsbMatch.Ambiguous =>
                "检测到多个可能的状态接口，已停止厂商查询。可预览适配报告，帮助核对接口。",
            Failure.Unsupported when card.Device.UsbMatch == UsbMatch.LayoutMismatch =>
                "设备编号已收录，但名称、版本或接口规格不符，暂未适配。可预览适配报告。",
            Failure.Unsupported when card.Device.ReceiverSlots > 0 && card.Active.PreviewEnabled =>
                "当前槽位或设备没有返回可用的电量功能。请确认设备已唤醒，并核对所选槽位。",
            Failure.Unsupported => UnsupportedExplanation(),
            Failure.Pending when card.Device.ListenOnly => "正在等待外设上报电量。可唤醒或使用设备，无需反复刷新。",
            Failure.Pending when CanInspectEarbuds => "正在等待耳机更新电量，无需反复刷新。",
            Failure.InvalidReport or Failure.Pending => "新读数未通过检查，保留上次结果，等待再次确认。",
            Failure.Timeout when card.Device.ListenOnly => "暂时没有新的电量上报。监听仍在进行，唤醒外设后会自动更新。",
            Failure.Timeout => "设备可能正在休眠。可在唤醒后重试。",
            Failure.Unavailable when CanInspectEarbuds => "耳机已连接，暂未收到能确认归属的电量。",
            Failure.Unavailable => "尚未收到新的电量，连接恢复后将自动重试。",
            Failure.SystemError => "系统读取异常。请检查连接，稍后重试或查看诊断。",
            _ when Current is { ChargeOnly: true } => "充电期间设备只报告充电状态，恢复上报后再显示电量。",
            _ when Current is { Tier: not null, Percent: null } => "设备只提供电量档位，不参与百分比提醒和历史曲线。",
            _ when Current is { Volts: not null, Percent: null } => "设备只提供电压，无法换算为可靠的电量百分比。",
            _ when Current is { Percent: not null, Gauge: { Kind: GaugeKind.WindowsCapacity } capacity } =>
                $"系统容量读数为 {capacity.Value}/{capacity.Maximum}，Windows 未提供测量时刻。",
            _ when Current is { Percent: not null, Gauge: { Kind: GaugeKind.HidStrength } strength } &&
                (strength.Minimum != 0 || strength.Maximum != 100) =>
                $"原始电量为 {strength.Value}，量程 {strength.Minimum}–{strength.Maximum}。百分比按量程换算。",
            _ when Current?.Source == Origin.Windows => "Windows 未提供测量时刻。显示首次观察到这一读数的时间。",
            _ when Current?.Source == Origin.BluetoothAdvert => Current.TenPercentSteps
                ? "来自已匹配的蓝牙广播，约每 10% 一档。未上报的耳机或充电盒不会补值。"
                : "来自已匹配的蓝牙广播。各部件独立上报，缺失时不补值。",
            _ when card.Device.Link == LinkKind.Receiver && !Combined => "接收器已识别。外设的具体型号需单独确认。",
            _ => "仅读取状态。硬件配置请使用官方工具。"
        };

    private string UnsupportedExplanation()
    {
        if (CanInspectEarbuds) return "耳机已连接，Windows 暂未提供电量。";
        if (card.Device.IsBluetooth && Online) return "蓝牙已连接，系统和设备暂未提供可用电量。";
        if (IndicatorGuide != null)
        {
            var state = card.Device.Link == LinkKind.Receiver
                ? "仅识别到接收器，暂时读不到键盘电量。"
                : "有线已连接，当前固件未返回电量。";
            return state + "查看百分比可切到已配对的蓝牙通道。";
        }
        if (card.Device.Kind == DeviceKind.Gamepad && !card.Device.IsSystemGamepad)
            return "当前接口没有电量报告。可在“设置 → 设备与历史”开启“读取手柄和游戏控制器电量”，再确认是否为同一手柄。";
        if (card.Device is { Link: LinkKind.Usb, Kind: DeviceKind.Other })
            return "未识别到可用的电量接口。普通 USB 配件也可能出现在这里，无需处理。";
        if (card.Device is { Link: LinkKind.Receiver, Vendor: Vendor.NuPhy, Kind: DeviceKind.Keyboard,
                UsbMatch: UsbMatch.IdentificationOnly })
            return "已识别 2.4G 接收器，无法确认键盘是否在线。电量暂未适配。可切换到蓝牙查看键盘上报的电量。" +
                (Combined ? "" : "如需共用设置，请在“显示”中绑定其他连接。");
        string reason = card.Device.Link switch
        {
            LinkKind.GamepadWireless or LinkKind.GamepadWired =>
                "Windows 已连接手柄，当前没有可用的电池报告。可在重新连接后重试。",
            LinkKind.Cable when ConnectedWithoutBattery(card.Active) => $"{Kind}已通过有线连接，暂时无法读取电量。",
            LinkKind.Receiver when card.Device.Kind is DeviceKind.Keyboard or DeviceKind.Mouse =>
                $"已识别 2.4G 接收器，无法确认{Kind}是否在线。电量暂未适配。",
            LinkKind.Usb => $"此 USB {Kind}的电量暂未适配。",
            _ => $"{Link}连接的电量暂未适配。"
        };
        if (!Combined) return reason + "可在“显示”中绑定同一台外设的其他连接。";
        return reason + (card.BoundConnections.Any(c => c.Link is LinkKind.Bluetooth or LinkKind.BluetoothLE)
            && !card.Device.IsBluetooth ? "切换到蓝牙后，收到读数就会自动显示。" : "切换连接后，收到读数就会自动显示。");
    }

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

    private static bool OtherAgesChanged(ChannelView channel, DateTimeOffset before, DateTimeOffset after)
    {
        if (before == after) return false;
        for (int i = 0; i < channel.Current.Count; i++)
        {
            var stamp = channel.Current[i].EvidenceAt;
            if (AgeBucket(before, stamp) != AgeBucket(after, stamp)) return true;
        }
        return false;
    }

    // Compare the displayed age rather than refreshing every binding on every timer tick.
    private static TimeSpan? AgeBucket(DateTimeOffset now, DateTimeOffset? at)
    {
        if (at == null) return null;
        var age = now - at.Value;
        if (age < TimeSpan.Zero) return TimeSpan.MinValue;
        return age.Days > 0 ? TimeSpan.FromDays(age.Days) : age.Hours > 0 ? TimeSpan.FromHours(age.Hours) :
            TimeSpan.FromMinutes(age.Minutes);
    }

    private string Age(DateTimeOffset? at) => AgeBucket(now, at) switch
    {
        null => "时间未知",
        { Days: < 0 } => "时间异常",
        { Days: > 0 } age => $"{age.Days} 天前",
        { Hours: > 0 } age => $"{age.Hours} 小时前",
        { Minutes: > 0 } age => $"{age.Minutes} 分钟前",
        _ => "刚刚"
    };

    public string IconLabel => card.Options.Icon == DeviceIcon.Automatic ? Kind : IconOption.LabelFor(card.Options.Icon);
    public string IconHint => card.Options.Icon == DeviceIcon.Automatic ? Kind : $"{Kind} · 自选图标 {IconLabel}";
    public string Glyph => GlyphFor(card.Options.Icon.Resolve(card.Device.Kind));
    internal static string GlyphFor(DeviceIcon icon) => icon switch
    {
        DeviceIcon.Gamepad => "M7 5 H17 Q20 5 21 10 L22.3 16 Q22.9 19.4 20.5 19.4 Q19.4 19.4 18.1 18 L15.4 15 H8.6 L5.9 18 Q4.6 19.4 3.5 19.4 Q1.1 19.4 1.7 16 L3 10 Q4 5 7 5 Z M5 10 H9 M7 8 V12 M15 11 H15.3 M17.7 8.8 H18",
        DeviceIcon.Mouse => "M12 2 C7.7 2 5 5.1 5 9.5 V14.5 C5 18.9 7.7 22 12 22 C16.3 22 19 18.9 19 14.5 V9.5 C19 5.1 16.3 2 12 2 Z M5 10 H19 M12 2 V10",
        DeviceIcon.Keyboard => "M4 4.5 H20 Q23 4.5 23 7.5 V16.5 Q23 19.5 20 19.5 H4 Q1 19.5 1 16.5 V7.5 Q1 4.5 4 4.5 Z M5 8.5 H5.5 M9.5 8.5 H10 M14 8.5 H14.5 M18.5 8.5 H19 M5 12 H5.5 M9.5 12 H10 M14 12 H14.5 M18.5 12 H19 M8 15.5 H16",
        DeviceIcon.Headset => "M3 15 V11 A9 9 0 0 1 21 11 V15 M5 12 H7 Q8 12 8 14 V19 Q8 21 6 21 H5 Q3 21 3 19 V14 Q3 12 5 12 Z M19 12 H17 Q16 12 16 14 V19 Q16 21 18 21 H19 Q21 21 21 19 V14 Q21 12 19 12 Z",
        DeviceIcon.Earbuds => "M6 12 H5 A3 3 0 0 1 2 9 V7 A4 4 0 0 1 6 3 H7 Q10 3 10 7 V19 Q10 21 8 21 Q6 21 6 19 Z M18 12 H19 A3 3 0 0 0 22 9 V7 A4 4 0 0 0 18 3 H17 Q14 3 14 7 V19 Q14 21 16 21 Q18 21 18 19 Z M5.5 7 V8 M18.5 7 V8",
        DeviceIcon.Speaker => "M7 2 H17 Q20 2 20 5 V19 Q20 22 17 22 H7 Q4 22 4 19 V5 Q4 2 7 2 Z M11 6 H13 M16 14 A4 4 0 1 1 8 14 A4 4 0 1 1 16 14 Z",
        DeviceIcon.Automatic => "M4 11 A8 8 0 0 1 18 6 L20 9 M20 4 V9 H15 M20 13 A8 8 0 0 1 6 18 L4 15 M4 20 V15 H9",
        _ => "M7 10 H17 V19 Q17 22 14 22 H10 Q7 22 7 19 Z M9 10 V2 H15 V10 M10 5 V6 M14 5 V6 M10 15 H14"
    };
}
