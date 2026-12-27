using System.Globalization;
using PeriDock.Application;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class PanelViewModel
{
    private ReminderTemplate defaults = ReminderTemplate.Standard;

    public string DefaultLow
    {
        get;
        set { if (field != value) { field = value; Raise(); ReminderDraftChanged(); } }
    } = "20";
    public string DefaultCritical
    {
        get;
        set { if (field != value) { field = value; Raise(); ReminderDraftChanged(); } }
    } = "10";
    public bool TemplatePending => DefaultLow != defaults.Low.ToString(CultureInfo.InvariantCulture) ||
        DefaultCritical != defaults.Critical.ToString(CultureInfo.InvariantCulture);

    private void ReminderDraftChanged()
    {
        Raise(nameof(TemplatePending)); Raise(nameof(TemplateHint)); Raise(nameof(CanApplyTemplate));
    }

    internal void SetReminderDefaults(ReminderTemplate saved)
    {
        defaults = saved;
        DefaultLow = saved.Low.ToString(CultureInfo.InvariantCulture);
        DefaultCritical = saved.Critical.ToString(CultureInfo.InvariantCulture);
        ReminderDraftChanged();
    }

    internal ReminderTemplate? ReadTemplate() =>
        int.TryParse(DefaultLow, NumberStyles.None, CultureInfo.InvariantCulture, out int low) &&
        int.TryParse(DefaultCritical, NumberStyles.None, CultureInfo.InvariantCulture, out int urgent) &&
        low is >= 1 and <= 95 && urgent >= 0 && urgent < low ? new(low, urgent) : null;

    public bool CanApplyTemplate => TemplatePending && ReadTemplate() != null;
    public string TemplateHint => ReadTemplate() == null ? "低电为 1–95%，紧急为 0% 以上且低于低电。" :
        TemplatePending ? "尚未应用。切页保留草稿，应用后仅影响新设备。" :
        "仅影响新设备。可在单台设备的“提醒”中单独修改。";

    public string? TestResult { get; private set; }
    public bool HasTestResult => TestResult != null;
    internal void SetTestResult(bool? requested, NotificationBlock block = NotificationBlock.None)
    {
        TestResult = requested switch
        {
            null => null,
            true => "已请求 Windows 显示测试提醒。请以实际横幅为准。",
            false => block switch
            {
                NotificationBlock.Policy => "仅本地预览，系统策略已禁用通知。",
                NotificationBlock.User => "仅本地预览，Windows 通知已关闭。",
                _ => "仅本地预览。系统暂不接收通知、正在显示其他提醒或测试过于频繁。"
            }
        };
        Raise(nameof(TestResult)); Raise(nameof(HasTestResult));
    }
}
