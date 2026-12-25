using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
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
    private (int? Percent, bool Warning, bool Critical, bool Paused)? last;
    public TrayAlerts Notifications { get; }
    private bool disposed;
    public event Action<string, string?>? Requested;

    public TrayService(Color accent)
    {
        this.accent = accent;
        menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        Item("打开 PeriDock", "open");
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
        var item = new Forms.ToolStripMenuItem(label);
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
        var card = DeviceLayout.TrayCard(cards);
        var value = card?.Percent;
        var key = (value, card?.IsLow == true, card?.IsCritical == true, paused);
        if (last != key)
        {
            var old = icon;
            icon = MakeIcon(value, key.Item2, key.Item3, paused, accent);
            notify.Icon = icon;
            old?.Dispose();
            last = key;
        }
        var title = paused ? "PeriDock · 监控已暂停" : card is null ? "PeriDock · 等待设备连接"
            : !card.Online ? $"PeriDock · {card.Title}  {(card.Paused ? "已暂停" : "未连接")}"
            : $"PeriDock · {card.Title}  {(value.HasValue ? value + "%" : "--")}";
        notify.Text = title.Length > 62 ? title[..61] + "…" : title;
        pause.Text = paused ? "恢复全部监控" : "暂停全部监控";
    }

    private void ShowAlert(Alert alert)
    {
        string part = alert.Part == Core.Cell.Main ? "" : " · " + DeviceRow.PartName(alert.Part, alert.Position, alert.Kind);
        notify.ShowBalloonTip(8000, alert.Severity == AlertSeverity.Critical ? "电量紧急" : "电量偏低",
            $"{alert.Name}{part} 剩余 {alert.Percent}%，请及时充电。", Forms.ToolTipIcon.Warning);
    }

    private static Icon MakeIcon(int? percent, bool warning, bool critical, bool paused, Color accent)
    {
        using var bitmap = new Bitmap(64, 64);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using var brush = new SolidBrush(paused ? Color.FromArgb(73, 93, 109) :
                critical ? Color.FromArgb(177, 33, 56) : warning ? Color.FromArgb(168, 76, 0) :
                accent);
            using var shape = new GraphicsPath();
            shape.AddArc(1, 2, 20, 20, 180, 90);
            shape.AddArc(43, 2, 20, 20, 270, 90);
            shape.AddArc(43, 42, 20, 20, 0, 90);
            shape.AddArc(1, 42, 20, 20, 90, 90);
            shape.CloseFigure();
            graphics.FillPath(brush, shape);
            if (paused)
            {
                graphics.FillRectangle(Brushes.White, 18, 16, 10, 32);
                graphics.FillRectangle(Brushes.White, 36, 16, 10, 32);
            }
            else if (percent is int n)
            {
                using var font = new Font("Segoe UI", n == 100 ? 32 : 45, FontStyle.Bold, GraphicsUnit.Pixel);
                using var format = new StringFormat(StringFormat.GenericTypographic)
                    { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                graphics.DrawString(n.ToString(System.Globalization.CultureInfo.InvariantCulture), font, Brushes.White, new PointF(32, 30), format);
            }
            else
            {
                using var pen = new Pen(Color.White, 5) { LineJoin = LineJoin.Round };
                graphics.DrawRectangle(pen, 12, 15, 35, 22);
                graphics.DrawLine(pen, 54, 23, 54, 30);
                graphics.FillRectangle(Brushes.White, 18, 21, 13, 10);
                graphics.DrawLine(pen, 10, 48, 51, 48);
            }
        }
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
