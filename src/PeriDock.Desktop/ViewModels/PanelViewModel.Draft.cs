using System.ComponentModel;
using System.Runtime.CompilerServices;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class PanelViewModel : INotifyDataErrorInfo
{
    private const string LeaveHint = "修改尚未保存，请保存或选择“放弃未保存项”。已生效的操作会保留。";
    // Re-pairing may complete during a background refresh. Keep the text in
    // memory for the original identity only. No preference is committed here.
    private sealed record ReceiverDraft(string Owner, string Alias, string Driver, string Low,
        string Critical, string Order, bool Muted, int Charge);
    private ReceiverDraft? receiverDraft;

    // The user may have begun typing on a temporary receiver row. Preserve
    // just those edits, never let its untouched defaults overwrite the group.
    private void AdoptResolvedSettings(DeviceSettings previous, DeviceSettings shared)
    {
        bool editing = HasDraft;
        if (Alias == (previous.Alias ?? "")) Alias = shared.Alias ?? "";
        if (DriverUrl == (previous.DriverUrl ?? "")) DriverUrl = shared.DriverUrl ?? "";
        if (int.TryParse(Low, out int low) && low == previous.Low) Low = shared.Low.ToString(System.Globalization.CultureInfo.CurrentCulture);
        if (int.TryParse(Critical, out int critical) && critical == previous.Critical)
            Critical = shared.Critical.ToString(System.Globalization.CultureInfo.CurrentCulture);
        if (int.TryParse(Order, out int order) && order == previous.Order) Order = shared.Order.ToString(System.Globalization.CultureInfo.CurrentCulture);
        if (Muted == previous.Muted) Muted = shared.Muted;
        if (ChargeTarget == previous.ChargeTarget)
            ChargeTargetIndex = shared.ChargeTarget switch { 80 => 1, 90 => 2, 100 => 3, _ => 0 };
        if (editing) Message("已识别原绑定组。保留了正在编辑的内容，请核对后保存。");
    }

    private void RestoreReceiverDraft(DeviceRow row)
    {
        if (receiverDraft is not { } draft || draft.Owner != row.Id || row.Card.Device.ReceiverSlots == 0) return;
        receiverDraft = null;
        Alias = draft.Alias;
        DriverUrl = draft.Driver;
        Low = draft.Low;
        Critical = draft.Critical;
        Order = draft.Order;
        Muted = draft.Muted;
        ChargeTargetIndex = draft.Charge;
        Message("已保留原配对设备的修改，核对后即可保存。");
    }
    public bool FocusDriver { get; private set; }
    public string Alias { get; set => SetDraft(ref field, value); } = "";
    public string DriverUrl { get; set => SetDraft(ref field, value); } = "";
    public string Low { get; set => SetDraft(ref field, value); } = "";
    public string Critical { get; set => SetDraft(ref field, value); } = "";
    public string Order { get; set => SetDraft(ref field, value); } = "";
    public bool Muted { get; set => SetDraft(ref field, value); }
    public int ChargeTargetIndex { get; set => SetDraft(ref field, value); }
    public bool CanOpenDriver => !string.IsNullOrWhiteSpace(DriverUrl) || Selected?.DefaultDriver != null;
    internal string? CustomDriver => string.IsNullOrWhiteSpace(DriverUrl) ? null : DriverUrl.Trim();
    private int ChargeTarget => ChargeTargetIndex switch { 1 => 80, 2 => 90, 3 => 100, _ => 0 };
    public string ChargeHint
    {
        get
        {
            if (ChargeTarget == 0 || Selected is not { } row) return "";
            if (Muted) return "静音时不弹出充电提醒。";
            if (row.Snoozed) return "已延后提醒，恢复后将复查充电状态。";
            var channel = row.Card.Active;
            if (!row.Online || channel.Error != Failure.None || channel.BusReleased || channel.Current.Count == 0)
                return "等待这条连接提供有效的电量和充电状态。";
            static bool Measured(RecordedCell sample) => sample is
                { EvidenceAt: not null, Value: { IsValid: true, Percent: not null, SampledAt: not null } };
            if (!channel.Current.Any(c => c.Value is { IsValid: true, Percent: not null }))
                return "此连接缺少电量百分比，暂时无法触发充电提醒。";
            if (!channel.Current.Any(Measured))
                return "此连接缺少采样时间，充电提醒暂不触发。";
            if (channel.Current.All(c => c.Value.Charge == ChargeState.Unknown))
                return "设备未报告充电状态，充电提醒暂不触发。";
            if (!channel.Current.Any(c => Measured(c) && c.Value.Charge != ChargeState.Unknown))
                return "同一部件需同时提供实测电量和充电状态，暂时无法触发提醒。";
            if (row.Card.Options.ChargeTarget == ChargeTarget && channel.ChargeStartedAtTarget)
                return "本轮首次读数已达目标，下轮充电再提醒。";
            if (ChargeTarget == 100)
                return "需先检测到充电，再由设备报告已充满。仅显示 100% 时不会提醒。";
            return $"同一轮充电中，电量从低于 {ChargeTarget}% 升至目标时提醒一次。";
        }
    }
    internal string? RejectedField { get; private set; }
    public bool HasErrors => RejectedField != null;
    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    System.Collections.IEnumerable INotifyDataErrorInfo.GetErrors(string? propertyName) =>
        RejectedField != null && RejectedField == propertyName ? new[] { Notice } : Array.Empty<string>();

    private void ClearRejection()
    {
        if (RejectedField is not { } field) return;
        RejectedField = null;
        ErrorsChanged?.Invoke(this, new(field));
        Raise(nameof(HasErrors));
    }

    // Immediate controls (pin, color, taskbar, pause) are never part of a pending edit.
    public bool HasDraft => Selected?.Card.Options is { } saved &&
        ((string.IsNullOrWhiteSpace(Alias) ? null : Alias.Trim()) != saved.Alias || CustomDriver != saved.DriverUrl ||
         !int.TryParse(Low, out int low) || low != saved.Low ||
         !int.TryParse(Critical, out int critical) || critical != saved.Critical ||
         !int.TryParse(Order, out int order) || order != saved.Order ||
         Muted != saved.Muted || ChargeTarget != saved.ChargeTarget);

    private void SetDraft<T>(ref T storage, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(storage, value)) return;
        storage = value;
        // Changing the low threshold also changes the allowed range of the critical threshold.
        if (Notice == LeaveHint || RejectedField == name ||
            RejectedField == nameof(Critical) && name == nameof(Low)) Message("");
        Raise(name);
        if (name == nameof(DriverUrl)) Raise(nameof(CanOpenDriver));
        if (name is nameof(ChargeTargetIndex) or nameof(Muted)) Raise(nameof(ChargeHint));
        Raise(nameof(HasDraft));
        if (HasMergeTarget)
        {
            if (HasDraft) UseOtherSettings = false;
            Raise(nameof(CanChooseSettings));
            Raise(nameof(BindingNote));
        }
    }

    internal bool CanLeaveDetails()
    {
        if (!CanLeaveRename()) return false;
        if (!HasDraft) return true;
        Message(LeaveHint);
        return false;
    }

    public bool TryEdit(out DeviceSettings result) => TryEdit(Selected?.Card.Options ?? new(), out result);

    // Start with the monitor's latest settings so saving a draft can't undo a just-applied switch.
    internal bool TryEdit(DeviceSettings current, out DeviceSettings result)
    {
        var issue = CheckDraft(current, out result);
        return issue == null || Reject(issue.Value.Field, issue.Value.Hint);
    }

    // Binding previews must never move focus, raise validation errors or save an edit.
    private (string Field, string Hint)? CheckDraft(DeviceSettings current, out DeviceSettings result)
    {
        result = current;
        if (CustomDriver is { } address && !DriverAddress.TryParse(address, out _))
            return (nameof(DriverUrl), DriverLauncher.InvalidAddress);
        if (!int.TryParse(Order, out int order) || order is < 0 or > 9999)
            return (nameof(Order), "默认顺序请填写 0 到 9999 之间的整数。");
        if (!int.TryParse(Low, out int low) || low is < 1 or > 95)
            return (nameof(Low), "低电量阈值请填写 1 到 95 之间的整数。");
        if (!int.TryParse(Critical, out int critical) || critical < 0 || critical >= low)
            return (nameof(Critical), $"紧急阈值需要低于 {low}%，可填写 0 到 {low - 1}。");

        var updated = current.WithAlias(Alias) with { Low = low, Critical = critical, Order = order,
            Muted = Muted, ChargeTarget = ChargeTarget, DriverUrl = CustomDriver };
        if (!updated.IsValid) return (nameof(Alias), InvalidAlias);
        result = updated;
        return null;
    }

    private bool Reject(string fieldName, string hint)
    {
        Message(hint);
        RejectedField = fieldName;
        ErrorsChanged?.Invoke(this, new(fieldName));
        Raise(nameof(HasErrors));
        Raise(nameof(RejectedField));
        return false;
    }
}
