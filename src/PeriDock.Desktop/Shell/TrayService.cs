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
    private readonly Forms.ContextMenuStrip menu;
    private readonly Forms.ToolStripMenuItem pause;
    private Icon? icon;
    private Color accent;
    private (TrayIndicator State, int Pixels)? last;
    public TrayAlerts Notifications { get; }
    private bool disposed;
    public event Action<string, string?>? Requested;

    public TrayService(Color accent)
    {
        this.accent = accent;
        menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        Item("打开 PeriDock", "open");
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("刷新设备", "refresh");
        pause = Item("暂停全部监控", "pause-all");
        Item("设置", "settings");
        menu.Items.Add(new Forms.ToolStripSeparator());
        Item("退出", "exit");
        notify = new Forms.NotifyIcon { ContextMenuStrip = menu, Text = "PeriDock" };
        notify.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Requested?.Invoke("toggle", null); };
        Notifications = new TrayAlerts(TimeProvider.System, () => !disposed && WindowsIntegration.MayInterrupt(), ShowAlert);
        notify.BalloonTipClicked += (_, _) => Requested?.Invoke("device", Notifications.Finish());
        notify.BalloonTipClosed += (_, _) => Notifications.Finish();
        Update([], false);
        notify.Visible = true;
    }

    private Forms.ToolStripMenuItem Item(string label, string command)
    {
        var item = new Forms.ToolStripMenuItem(label) { Padding = new Forms.Padding(6, 4, 6, 4) };
        item.Click += (_, _) => Requested?.Invoke(command, null);
        menu.Items.Add(item);
        return item;
    }

    public void SetAccent(Color color, IReadOnlyList<DeviceCard> cards, bool paused)
    {
        accent = color;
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
            icon = MakeIcon(key, accent, pixels);
            notify.Icon = icon;
            old?.Dispose();
            last = (key, pixels);
        }
        notify.Text = title;
        pause.Text = paused ? "恢复全部监控" : "暂停全部监控";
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
