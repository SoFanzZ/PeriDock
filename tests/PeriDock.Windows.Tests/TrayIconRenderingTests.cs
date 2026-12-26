using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TrayIconRenderingTests
{
    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(28)]
    [InlineData(32)]
    [InlineData(40)]
    [InlineData(48)]
    [InlineData(64)]
    [InlineData(128)]
    public void NativeIconUsesThemeSwatchAndPreservesTheBatteryAndDock(int pixels)
    {
        foreach (var theme in ThemePalette.All)
        {
            var swatch = theme.Swatch.Color;
            var color = Color.FromArgb(swatch.R, swatch.G, swatch.B);
            using var icon = new TrayIconRenderer(theme.TrayColor, pixels).CreateIcon();
            Assert.Equal(new Size(pixels, pixels), icon.Size);
            using var image = icon.ToBitmap();
            Assert.InRange(image.GetPixel(0, 0).A, 0, 40);
            Assert.Equal(color.ToArgb(), image.GetPixel(pixels / 2, pixels / 8).ToArgb());
            bool White(int x, int y) => image.GetPixel(x, y) is { A: > 220, R: > 125, G: > 125, B: > 125 };
            int x = pixels / 2;
            int mid = (int)(pixels * 0.405);
            // The top, bottom and dock are three separate strokes on the right of the fill.
            int scan = (int)(pixels * 0.61);
            int lines = Enumerable.Range(1, pixels - 1).Count(y => White(scan, y) && !White(scan, y - 1));
            Assert.True(lines == 3, $"Expected three strokes at {pixels}px for {theme.Name}, got {lines}.");
            Assert.True(White((int)(pixels * 0.4), mid));
            Assert.False(White(scan, mid));
            Assert.Contains(Enumerable.Range(x, pixels - x), col => col >= pixels * 0.76 && White(col, mid));
        }
    }

    [Fact]
    public void ArtworkKeyUsesOnlyTheThemeAndShellSize()
    {
        var themes = ThemePalette.All;
        var keys = themes.Select(p => new TrayIconRenderer(p.TrayColor, 16)).ToArray();
        Assert.Equal(themes.Count, keys.Distinct().Count());
        Assert.Equal(keys[0], new TrayIconRenderer(themes[0].TrayColor, 16));
        Assert.NotEqual(keys[0], keys[0] with { Pixels = 24 });
        if (Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        const int column = 72, half = 124;
        using var sheet = new Bitmap(column * keys.Length, half * 2);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(37, 39, 46));
            g.FillRectangle(Brushes.WhiteSmoke, 0, half, sheet.Width, half);
            foreach (var (size, center) in new[] { (48, 34), (24, 80), (16, 106) })
            for (int i = 0; i < keys.Length; i++)
            {
                using var icon = (keys[i] with { Pixels = size }).CreateIcon();
                using var image = icon.ToBitmap();
                int left = column * i + (column - size) / 2;
                g.DrawImageUnscaled(image, left, center - size / 2);
                g.DrawImageUnscaled(image, left, half + center - size / 2);
            }
        }
        sheet.Save(Path.Combine(folder, "simulated-tray-icons.png"), ImageFormat.Png);
    }
}
