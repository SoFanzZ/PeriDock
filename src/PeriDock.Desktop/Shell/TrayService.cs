using System.Drawing;
using Forms = System.Windows.Forms;
using PeriDock.Application;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.Shell;

internal sealed class TrayService : IDisposable
{
    private readonly Forms.NotifyIcon notify;
    private readonly TrayMenu menu;
    private Icon? icon;
    private ThemePalette theme;
    private TrayIconRenderer? last;
    public TrayAlerts Notifications { get; }
    private bool disposed;
    public event Action<string, string?>? Requested;

    public TrayService(ThemePalette palette, Func<bool> canRefresh)
        : this(palette, canRefresh, new Forms.NotifyIcon())
    {
        notify.Visible = true;
    }

    // Own the supplied icon. Populate it before registering it with Explorer.
    internal TrayService(ThemePalette palette, Func<bool> canRefresh, Forms.NotifyIcon notifyIcon)
    {
        theme = palette;
        menu = new TrayMenu(theme, command => Requested?.Invoke(command, null), canRefresh);
        notify = notifyIcon;
        notify.ContextMenuStrip = menu;
        notify.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Requested?.Invoke("toggle", null); };
        Notifications = new TrayAlerts(TimeProvider.System, () => !disposed && WindowsIntegration.MayInterrupt(), ShowAlert);
        notify.BalloonTipClicked += (_, _) => Requested?.Invoke("notice-click", Notifications.Finish());
        notify.BalloonTipClosed += (_, _) => Notifications.Finish(closed: true);
        try { Update([], false); }
        catch { Dispose(); throw; }
    }

    public void SetTheme(ThemePalette palette, IReadOnlyList<DeviceCard> cards, bool paused)
    {
        theme = palette;
        Update(cards, paused);
    }

    public void Update(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        if (disposed) return;
        // Read the system metric on existing updates so scale changes invalidate a cached HICON.
        int pixels = Math.Clamp(Forms.SystemInformation.SmallIconSize.Width, 16, 128);
        var artwork = new TrayIconRenderer(theme.TrayColor, pixels);
        if (last != artwork)
        {
            var replacement = artwork.CreateIcon();
            try { notify.Icon = replacement; }
            catch { replacement.Dispose(); throw; }
            icon?.Dispose();
            icon = replacement;
            last = artwork;
        }
        var title = TrayTooltip.Resolve(cards, paused);
        if (notify.Text != title) notify.Text = title;
        menu.UpdateState(theme, paused);
    }

    public bool TestReminder() => Notifications.TryTest(() =>
        notify.ShowBalloonTip(8000, "PeriDock · 测试提醒", "提醒功能测试，不影响设备电量或提醒设置。",
            Forms.ToolTipIcon.Info));

    private void ShowAlert(Alert alert)
    {
        string part = alert.Part == Core.Cell.Main && alert.Position is Core.BatteryPosition.Unspecified or Core.BatteryPosition.Main ? "" : " · " + DeviceRow.PartName(alert.Part, alert.Position, alert.Kind);
        if (alert.Severity is AlertSeverity.Full or AlertSeverity.Target)
        {
            notify.ShowBalloonTip(8000, alert.Severity == AlertSeverity.Full ? "设备已充满" : "已达到充电目标",
                $"{alert.Name}{part} 当前电量 {alert.Percent}%。", Forms.ToolTipIcon.Info);
            return;
        }
        notify.ShowBalloonTip(8000, alert.Severity == AlertSeverity.Critical ? "电量紧急" : "电量偏低",
            $"{alert.Name}{part} 剩余 {alert.Percent}%，请及时充电。", Forms.ToolTipIcon.Warning);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        notify.Visible = false;
        notify.Dispose();
        menu.Dispose();
        icon?.Dispose();
    }
}
