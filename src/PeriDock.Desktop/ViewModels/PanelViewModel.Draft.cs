using System.ComponentModel;
using System.Runtime.CompilerServices;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.Shell;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class PanelViewModel : INotifyDataErrorInfo
{
    private const string LeaveHint = "有修改尚未保存。请保存设置，或选择下方的“放弃修改”。";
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
        Raise(nameof(HasDraft));
    }

    internal bool CanLeaveDetails()
    {
        if (!HasDraft) return true;
        Message(LeaveHint);
        return false;
    }

    public bool TryEdit(out DeviceSettings result) => TryEdit(Selected?.Card.Options ?? new(), out result);

    // Start with the monitor's latest settings so saving a draft can't undo a just-applied switch.
    internal bool TryEdit(DeviceSettings current, out DeviceSettings result)
    {
        result = current;
        if (CustomDriver is { } address && !DriverAddress.TryParse(address, out _))
            return Reject(nameof(DriverUrl), DriverLauncher.InvalidAddress);
        if (!int.TryParse(Order, out int order) || order is < 0 or > 9999)
            return Reject(nameof(Order), "默认顺序请填写 0 到 9999 之间的整数。");
        if (!int.TryParse(Low, out int low) || low is < 1 or > 95)
            return Reject(nameof(Low), "低电量阈值请填写 1 到 95 之间的整数。");
        if (!int.TryParse(Critical, out int critical) || critical < 0 || critical >= low)
            return Reject(nameof(Critical), $"紧急阈值需要低于 {low}%，可填写 0 到 {low - 1}。");

        var updated = current.WithAlias(Alias) with { Low = low, Critical = critical, Order = order,
            Muted = Muted, ChargeTarget = ChargeTarget, DriverUrl = CustomDriver };
        if (!updated.IsValid) return Reject(nameof(Alias), InvalidAlias);
        result = updated;
        return true;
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
