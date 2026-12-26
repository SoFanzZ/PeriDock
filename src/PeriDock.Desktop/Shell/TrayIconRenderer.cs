using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PeriDock.Desktop.Shell;

// Only the application theme and the shell's target size affect the tray artwork.
internal readonly record struct TrayIconRenderer(Color Accent, int Pixels)
{
    internal Icon CreateIcon()
    {
        using var bitmap = Render();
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

    private Bitmap Render()
    {
        var image = new Bitmap(Pixels, Pixels);
        try
        {
            using var g = Graphics.FromImage(image);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            // Same silhouette as PeriDock.ico (eng/New-ApplicationIcon.ps1).
            // Align the outline to whole pixel edges at the smallest shell size.
            g.ScaleTransform(Pixels / 64f, Pixels / 64f);
            using var background = new SolidBrush(Accent);
            using var tile = new GraphicsPath();
            tile.AddRoundedRectangle(new RectangleF(0, 0, 64, 64), new SizeF(30, 30));
            g.FillPath(background, tile);
            using var stroke = new Pen(Color.White, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            bool small = Pixels == 16;
            var body = small ? new RectangleF(14, 14, 32, 24) : new RectangleF(14, 16, 32, 21);
            g.DrawRoundedRectangle(stroke, body, new SizeF(10, 10));
            using var cell = new SolidBrush(Color.FromArgb(178, Color.White));
            g.FillRoundedRectangle(cell, small ? new RectangleF(20, 20, 16, 12) : new RectangleF(20, 22, 14, 9),
                new SizeF(4, 4));
            float terminal = small ? 54 : 52;
            g.DrawLine(stroke, terminal, 24, terminal, small ? 28 : 29);
            float dock = small ? 46 : 47;
            g.DrawLine(stroke, 13, dock, 50, dock);
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }
}
