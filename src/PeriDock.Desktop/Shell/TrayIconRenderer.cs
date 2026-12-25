using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;

namespace PeriDock.Desktop.Shell;

// Work on a 16-unit grid, rasterized at the shell's destination size. This keeps the
// digits and the negative space between them intact at 100% Windows scaling.
internal static class TrayIconRenderer
{
    internal static Bitmap Render(TrayIndicator state, Color accent, int pixels)
    {
        var image = new Bitmap(pixels, pixels);
        try
        {
            using var g = Graphics.FromImage(image);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(pixels / 16f, pixels / 16f);
            using var background = new SolidBrush(state.Background(accent));
            using var tile = new GraphicsPath();
            tile.AddRoundedRectangle(new RectangleF(0, 0, 16, 16), new SizeF(8, 8));
            g.FillPath(background, tile);
            using var edge = new Pen(Color.FromArgb(54, Color.White), 1);
            g.DrawPath(edge, tile);
            if (state.Mark == TrayMark.Paused)
            {
                g.FillRectangle(Brushes.White, 5, 4, 2, 8);
                g.FillRectangle(Brushes.White, 9, 4, 2, 8);
            }
            else if (state.Percent is int value)
            {
                if (state.HasSymbol) DrawSymbol(g, state.Mark);
                if (value == 100) DrawHundred(g, state.HasSymbol);
                else DrawDigits(g, value, state.HasSymbol);
            }
            else
            {
                using var pen = new Pen(Color.White, 1.4f) { LineJoin = LineJoin.Round };
                g.DrawRectangle(pen, 3, 4, 9, 6);
                g.DrawLine(pen, 14, 6, 14, 8);
                g.FillRectangle(Brushes.White, 5, 6, 3, 2);
                g.DrawLine(pen, 2, 12.5f, 13, 12.5f);
            }
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    private static void DrawDigits(Graphics g, int value, bool marked)
    {
        // Font can fall back to the system face if the requested family is unavailable.
        using var font = new Font("Segoe UI Semibold", 48, GraphicsUnit.Pixel);
        using var family = font.FontFamily;
        using var path = new GraphicsPath();
        using var format = StringFormat.GenericTypographic;
        path.AddString(value.ToString(CultureInfo.InvariantCulture), family,
            (int)font.Style, font.Size, PointF.Empty, format);
        var bounds = path.GetBounds();
        float height = marked ? 7 : 10;
        float scaleY = height / bounds.Height;
        float scaleX = Math.Min(12.5f / bounds.Width, scaleY);
        using var fit = new Matrix(scaleX, 0, 0, scaleY,
            8 - (bounds.Left + bounds.Width / 2) * scaleX, (marked ? 7 : 3) - bounds.Top * scaleY);
        path.Transform(fit);
        g.FillPath(Brushes.White, path);
    }

    // 100 is the only three-digit reading. Give both zeroes a full-height counter
    // and leave a clear pixel between them even on a 16x16 tray.
    private static void DrawHundred(Graphics g, bool marked)
    {
        float top = marked ? 7 : 4;
        float height = marked ? 7 : 8;
        g.FillPolygon(Brushes.White, new PointF[]
        {
            new(1, top + 1.25f), new(3.1f, top), new(4, top), new(4, top + height),
            new(2.6f, top + height), new(2.6f, top + 1.8f), new(1, top + 2.65f)
        });
        using var rings = new GraphicsPath(FillMode.Alternate);
        for (int x = 5; x <= 10; x += 5)
        {
            rings.AddRoundedRectangle(new RectangleF(x, top, 4, height), new SizeF(4, 5));
            rings.AddRoundedRectangle(new RectangleF(x + 1.17f, top + 1.25f, 1.66f, height - 2.5f),
                new SizeF(1.66f, 2.5f));
        }
        g.FillPath(Brushes.White, rings);
    }

    private static void DrawSymbol(Graphics g, TrayMark mark)
    {
        switch (mark)
        {
            case TrayMark.Charging:
                g.FillPolygon(Brushes.White, new PointF[]
                {
                    new(7.5f, 1), new(5.3f, 3.8f), new(8.1f, 3.8f), new(6.9f, 6.2f),
                    new(11.2f, 2.8f), new(8.2f, 2.8f), new(9.7f, 1)
                });
                break;
            case TrayMark.Full:
                using (var pen = new Pen(Color.White, 1.75f)
                    { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                    g.DrawLines(pen, new PointF[] { new(5.4f, 3.4f), new(7.2f, 5.1f), new(10.6f, 1.8f) });
                break;
            default:
                g.FillRectangle(Brushes.White, 7.25f, 1, 1.5f, 3);
                g.FillEllipse(Brushes.White, 7.2f, 4.6f, 1.6f, 1.6f);
                break;
        }
    }
}
