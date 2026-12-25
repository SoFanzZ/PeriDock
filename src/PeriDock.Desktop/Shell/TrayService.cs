using System.Drawing;
using System.Drawing.Drawing2D;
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
    private TrayIndicator? last;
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
        var (key, title) = TrayIndicator.Resolve(cards, paused);
        if (last != key)
        {
            var old = icon;
            icon = MakeIcon(key, accent);
            notify.Icon = icon;
            old?.Dispose();
            last = key;
        }
        notify.Text = title;
        pause.Text = paused ? "恢复全部监控" : "暂停全部监控";
    }

    private void ShowAlert(Alert alert)
    {
        string part = alert.Part == Core.Cell.Main ? "" : " · " + DeviceRow.PartName(alert.Part, alert.Position, alert.Kind);
        notify.ShowBalloonTip(8000, alert.Severity == AlertSeverity.Critical ? "电量紧急" : "电量偏低",
            $"{alert.Name}{part} 剩余 {alert.Percent}%，请及时充电。", Forms.ToolTipIcon.Warning);
    }

    private static Icon MakeIcon(TrayIndicator state, Color accent)
    {
        using var bitmap = new Bitmap(64, 64);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(state.Background(accent));
            using var shape = new GraphicsPath();
            shape.AddArc(1, 2, 20, 20, 180, 90);
            shape.AddArc(43, 2, 20, 20, 270, 90);
            shape.AddArc(43, 42, 20, 20, 0, 90);
            shape.AddArc(1, 42, 20, 20, 90, 90);
            shape.CloseFigure();
            graphics.FillPath(brush, shape);
            if (state.Mark == TrayMark.Paused)
            {
                graphics.FillRectangle(Brushes.White, 18, 16, 10, 32);
                graphics.FillRectangle(Brushes.White, 36, 16, 10, 32);
            }
            else if (state.Percent is int n)
            {
                if (state.HasSymbol) DrawSymbol(graphics, state.Mark);
                DrawPercent(graphics, n, state.HasSymbol);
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

    private static void DrawSymbol(Graphics graphics, TrayMark mark)
    {
        if (mark == TrayMark.Charging)
        {
            graphics.FillPolygon(Brushes.White, new Point[]
            {
                new(33, 4), new(21, 16), new(30, 16), new(26, 24),
                new(44, 10), new(35, 10), new(39, 4)
            });
        }
        else if (mark == TrayMark.Full)
        {
            using var tick = new Pen(Color.White, 5)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            graphics.DrawLines(tick, new Point[] { new(22, 13), new(29, 20), new(42, 7) });
        }
        else
        {
            graphics.FillRectangle(Brushes.White, 29, 5, 6, 11);
            graphics.FillEllipse(Brushes.White, 29, 18, 6, 6);
        }
    }

    // Fit the actual glyphs below the mark so a three-digit reading remains unobstructed.
    private static void DrawPercent(Graphics graphics, int percent, bool hasSymbol)
    {
        using var family = new FontFamily("Segoe UI");
        using var digits = new GraphicsPath();
        using var format = StringFormat.GenericTypographic;
        digits.AddString(percent.ToString(System.Globalization.CultureInfo.InvariantCulture), family,
            (int)FontStyle.Bold, 48, PointF.Empty, format);
        var box = digits.GetBounds();
        var scale = Math.Min(54 / box.Width, (hasSymbol ? 30 : 40) / box.Height);
        using var transform = new Matrix(scale, 0, 0, scale,
            32 - (box.Left + box.Width / 2) * scale,
            (hasSymbol ? 42 : 32) - (box.Top + box.Height / 2) * scale);
        digits.Transform(transform);
        graphics.FillPath(Brushes.White, digits);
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
