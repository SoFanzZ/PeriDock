using System.Drawing;
using System.Runtime.InteropServices;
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
    private (TrayIndicator State, int Pixels)? last;
    public TrayAlerts Notifications { get; }
    private bool disposed;
    public event Action<string, string?>? Requested;

    public TrayService(ThemePalette palette, Func<bool> canRefresh)
    {
        theme = palette;
        menu = new TrayMenu(theme, command => Requested?.Invoke(command, null), canRefresh);
        notify = new Forms.NotifyIcon { ContextMenuStrip = menu, Text = "PeriDock" };
        notify.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Requested?.Invoke("toggle", null); };
        Notifications = new TrayAlerts(TimeProvider.System, () => !disposed && WindowsIntegration.MayInterrupt(), ShowAlert);
        notify.BalloonTipClicked += (_, _) =>
        {
            if (Notifications.Finish() is { } id) Requested?.Invoke("device", id);
        };
        notify.BalloonTipClosed += (_, _) => Notifications.Finish();
        Update([], false);
        notify.Visible = true;
    }

    public void SetTheme(ThemePalette palette, IReadOnlyList<DeviceCard> cards, bool paused)
    {
        theme = palette;
        last = null;
        Update(cards, paused);
    }

    public void Update(IReadOnlyList<DeviceCard> cards, bool paused)
    {
        if (disposed) return;
        var (key, title) = TrayIndicator.Resolve(cards, paused);
        // Read the system metric on existing updates so scale changes invalidate a cached HICON.
        int pixels = Math.Clamp(Forms.SystemInformation.SmallIconSize.Width, 16, 128);
        if (last != (key, pixels))
        {
            var old = icon;
            icon = MakeIcon(key, theme.TrayColor, pixels);
            notify.Icon = icon;
            old?.Dispose();
            last = (key, pixels);
        }
        notify.Text = title;
        menu.UpdateState(theme, paused);
    }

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

    internal static Icon MakeIcon(TrayIndicator state, Color accent, int pixels)
    {
        using var bitmap = TrayIconRenderer.Render(state, accent, pixels);
        var raw = bitmap.GetHicon();
        try
        {
            using var wrapper = Icon.FromHandle(raw);
            return (Icon)wrapper.Clone();
        }
        finally { DestroyIcon(raw); }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint handle);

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
