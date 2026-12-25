using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using PeriDock.Application;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TrayIconRenderingTests
{
    private static readonly Color Chestnut = Color.FromArgb(133, 79, 57);
    private static readonly TrayIndicator[] Examples =
    [
        new(100, AlertSeverity.None, TrayMark.None), new(68, AlertSeverity.None, TrayMark.None),
        new(41, AlertSeverity.None, TrayMark.None), new(18, AlertSeverity.Low, TrayMark.None),
        new(7, AlertSeverity.Critical, TrayMark.None), new(80, AlertSeverity.None, TrayMark.Charging),
        new(100, AlertSeverity.None, TrayMark.Full), new(null, AlertSeverity.None, TrayMark.Paused), default
    ];

    private static bool IsInk(Color color) => color is { A: > 200, R: > 180, G: > 165, B: > 165 };

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    [InlineData(48)]
    public void TrayBitmapsKeepVisibleDigitsAndMarksAtShellSize(int pixels)
    {
        foreach (var sample in Examples)
        {
            using var icon = TrayService.MakeIcon(sample, Chestnut, pixels);
            Assert.Equal(new Size(pixels, pixels), icon.Size);
            using var bitmap = icon.ToBitmap();
            Assert.True(bitmap.GetPixel(0, 0).A < 50);
            int ink = 0, symbol = 0;
            for (int y = 0; y < pixels; y++)
            for (int x = 0; x < pixels; x++)
            {
                if (!IsInk(bitmap.GetPixel(x, y))) continue;
                Assert.InRange(x, 1, pixels - 2);
                Assert.InRange(y, 1, pixels - 2);
                if (sample.HasSymbol && y < pixels * 0.4) symbol++;
                else ink++;
            }
            Assert.True(ink >= pixels / 2, $"Missing or faint numeral for {sample} at {pixels}px.");
            if (sample.HasSymbol) Assert.True(symbol >= 3, $"Missing mark for {sample} at {pixels}px.");
        }
    }

    [Fact]
    public void HundredHasTwoOpenCountersAndSeparateStems()
    {
        foreach (var mark in new[] { TrayMark.None, TrayMark.Full, TrayMark.Charging })
        {
            using var bitmap = TrayIconRenderer.Render(new(100, AlertSeverity.None, mark), Chestnut, 16);
            int y = mark == TrayMark.None ? 8 : 10;
            foreach (int x in new[] { 3, 5, 8, 10, 13 }) Assert.True(IsInk(bitmap.GetPixel(x, y)));
            foreach (int x in new[] { 4, 6, 7, 9, 11, 12 }) Assert.False(IsInk(bitmap.GetPixel(x, y)));
        }
    }

    [Fact]
    public void EveryWholePercentageHasDistinctSmallArtwork()
    {
        var seen = new HashSet<string>();
        for (int value = 0; value <= 100; ++value)
        {
            using var image = TrayIconRenderer.Render(new(value, AlertSeverity.None, TrayMark.None), Chestnut, 16);
            var mask = new char[16 * 16];
            for (int y = 0; y < 16; y++)
            for (int x = 0; x < 16; x++)
                mask[y * 16 + x] = IsInk(image.GetPixel(x, y)) ? '+' : '.';
            Assert.True(seen.Add(new string(mask)), $"Duplicate glyph for {value}.");
        }
        if (Environment.GetEnvironmentVariable("PERIDOCK_TEST_RENDER") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        using var sheet = new Bitmap(48 * Examples.Length, 168);
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(41, 42, 46));
            g.FillRectangle(Brushes.WhiteSmoke, 0, 84, sheet.Width, 84);
            int row = 0;
            foreach (int size in new[] { 16, 24, 20, 32 })
            {
                for (int i = 0; i < Examples.Length; i++)
                {
                    using var image = TrayIconRenderer.Render(Examples[i], Chestnut, size);
                    g.DrawImageUnscaled(image, 48 * i + (48 - size) / 2, 42 * row + (42 - size) / 2);
                }
                row++;
            }
        }
        sheet.Save(Path.Combine(folder, "simulated-tray-icons.png"), ImageFormat.Png);
    }
}
