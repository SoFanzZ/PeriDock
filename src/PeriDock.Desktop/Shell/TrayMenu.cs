using System.Drawing;
using System.Drawing.Drawing2D;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop.Shell;

// Keep native menu navigation, accessibility and DPI handling. Only paint the surface and glyphs.
internal sealed class TrayMenu : Forms.ContextMenuStrip
{
    private readonly Forms.ToolStripMenuItem refresh;
    private readonly Forms.ToolStripMenuItem pause;
    private readonly Action<string> request;
    private readonly Func<bool> canRefresh;
    private ThemePalette theme;
    private bool paused;
    private readonly Font menuFont;

    internal TrayMenu(ThemePalette theme, Action<string> request, Func<bool> canRefresh)
    {
        menuFont = new Font(Font.FontFamily, Math.Max(10f, Font.SizeInPoints), Font.Style);
        Font = menuFont;
        this.theme = theme;
        this.request = request;
        this.canRefresh = canRefresh;
        AddItem("打开 PeriDock", "open");
        AddItem("管理设备", "all");
        AddItem("任务栏电量", "taskbar-settings");
        AddItem("设备诊断", "diagnostic-settings");
        AddItem("设置", "settings");
        Items.Add(new Forms.ToolStripSeparator());
        refresh = AddItem("刷新设备", "refresh");
        pause = AddItem("暂停全部监控", "pause-all");
        Items.Add(new Forms.ToolStripSeparator());
        AddItem("退出 PeriDock", "exit");
        Padding = new Forms.Padding(Padding.Left, 5, Padding.Right, 5);
        Opening += (_, _) => Prepare(Forms.SystemInformation.HighContrast);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) menuFont.Dispose();
    }

    private Forms.ToolStripMenuItem AddItem(string label, string command)
    {
        var item = new Forms.ToolStripMenuItem(label) { Name = command, Padding = new Forms.Padding(5, 5, 7, 5) };
        item.Click += (_, _) => request(command);
        Items.Add(item);
        return item;
    }

    internal void UpdateState(ThemePalette palette, bool isPaused)
    {
        theme = palette;
        paused = isPaused;
        if (Visible) Prepare(Forms.SystemInformation.HighContrast);
    }

    internal void Prepare(bool highContrast)
    {
        pause.Text = paused ? "恢复全部监控" : "暂停全部监控";
        refresh.Enabled = !paused && canRefresh();
        ShowImageMargin = !highContrast;
        if (highContrast)
            RenderMode = Forms.ToolStripRenderMode.System;
        else if (Renderer is not TrayMenuRenderer current || current.Theme != theme || current.Paused != paused)
            Renderer = new TrayMenuRenderer(theme, paused);
    }
}

internal sealed class TrayMenuRenderer(ThemePalette theme, bool paused) : Forms.ToolStripRenderer
{
    public ThemePalette Theme { get; } = theme;
    public bool Paused { get; } = paused;

    protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e) =>
        e.Graphics.Clear(Theme.DrawingColor("Surface"));

    protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(Theme.DrawingColor("Edge"));
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(Theme.DrawingColor("Rule"));
        int y = e.Item.Height / 2;
        int inset = e.Item.Height + 3;
        e.Graphics.DrawLine(pen, inset, y, VisibleWidth(e) - inset, y);
    }

    // WinForms can give an item a wider logical rectangle than the actual drop-down.
    private static int VisibleWidth(Forms.ToolStripItemRenderEventArgs e) =>
        Math.Min(e.Item.Width, (e.ToolStrip?.ClientSize.Width ?? e.Item.Width) - e.Item.Bounds.Left);

    private Color TextColor(Forms.ToolStripItem item)
    {
        if (!item.Enabled) return Color.FromArgb(174, Theme.DrawingColor("Secondary"));
        if (!item.Selected) return Theme.DrawingColor("Ink");
        return Theme.DrawingColor(item.Name == "exit" ? "Critical" : "Accent");
    }

    protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
    {
        var label = e.TextRectangle;
        var bounds = new RectangleF(label.Left, 0, Math.Max(1, VisibleWidth(e) - label.Left), e.Item.Height);
        using var ink = new SolidBrush(TextColor(e.Item));
        using var format = new StringFormat(StringFormatFlags.NoWrap) { LineAlignment = StringAlignment.Center };
        var graphics = e.Graphics;
        var hint = graphics.TextRenderingHint;
        try
        {
            graphics.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            graphics.DrawString(e.Text, e.Item.Font, ink, bounds, format);
        }
        finally { graphics.TextRenderingHint = hint; }
    }

    protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
    {
        var g = e.Graphics;
        var saved = g.Save();
        try
        {
            var item = e.Item;
            float scale = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (item.Selected && item.Enabled && VisibleWidth(e) > 8 * scale && item.Height > 2)
            {
                using var fill = new SolidBrush(Theme.DrawingColor(item.Name == "exit" ? "CriticalSoft" : "AccentSoft"));
                g.FillRoundedRectangle(fill, new RectangleF(4 * scale, 1, VisibleWidth(e) - 8 * scale, item.Height - 2),
                    new SizeF(5 * scale, 5 * scale));
            }
            g.TranslateTransform(8 * scale, (item.Height - 16 * scale) / 2);
            g.ScaleTransform(scale, scale);
            using var p = new Pen(item.Selected || !item.Enabled ? TextColor(item) : Theme.DrawingColor("Secondary"), 1.65f)
                { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            switch (item.Name)
            {
                case "open":
                    g.DrawRoundedRectangle(p, new RectangleF(1.5f, 2, 13, 9), new SizeF(2, 2));
                    g.DrawLine(p, 5, 14, 11, 14);
                    break;
                case "all":
                    g.DrawRoundedRectangle(p, new RectangleF(1, 4, 9, 8), new SizeF(1.5f, 1.5f));
                    g.DrawLine(p, 4, 9, 7, 9);
                    g.DrawRoundedRectangle(p, new RectangleF(12, 3, 3, 10), new SizeF(1.5f, 1.5f));
                    break;
                case "taskbar-settings":
                    g.DrawRoundedRectangle(p, new RectangleF(1, 4, 12, 8), new SizeF(1.5f, 1.5f));
                    g.DrawLine(p, 15, 7, 15, 9);
                    g.DrawLine(p, 4, 7, 4, 9); g.DrawLine(p, 7, 7, 7, 9);
                    break;
                case "diagnostic-settings":
                    g.DrawEllipse(p, 1, 1, 10, 10);
                    g.DrawLine(p, 9.7f, 9.7f, 14, 14);
                    g.DrawLine(p, 4, 6, 8, 6);
                    g.DrawLine(p, 6, 4, 6, 8);
                    break;
                case "settings":
                    g.DrawLine(p, 2, 5, 8, 5); g.DrawLine(p, 12, 5, 14, 5); g.DrawEllipse(p, 8, 3, 4, 4);
                    g.DrawLine(p, 2, 11, 4, 11); g.DrawLine(p, 8, 11, 14, 11); g.DrawEllipse(p, 4, 9, 4, 4);
                    break;
                case "refresh":
                    g.DrawArc(p, 2, 2, 12, 12, 14, 315);
                    g.DrawLine(p, 13.5f, 1.5f, 13.5f, 5); g.DrawLine(p, 10, 5, 13.5f, 5);
                    break;
                case "pause-all" when Paused:
                    g.DrawPolygon(p, new Point[] { new(4, 2), new(13, 8), new(4, 14) });
                    break;
                case "pause-all":
                    g.DrawLine(p, 5, 3, 5, 13); g.DrawLine(p, 11, 3, 11, 13);
                    break;
                case "exit":
                    g.DrawArc(p, 2, 2, 12, 12, 310, 280);
                    g.DrawLine(p, 8, 1, 8, 7);
                    break;
            }
        }
        finally { g.Restore(saved); }
    }
}
