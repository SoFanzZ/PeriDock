using System.Windows.Media;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TaskbarInkTests
{
    [Fact]
    public void CustomDeviceColorsKeepExactRgbWhenReadableAndAdaptOnMatchingBackgrounds()
    {
        var automatic = Brushes.DimGray;
        foreach (int rgb in new[] { 0x000000, 0xFFFFFF, 0x0EA5E9, 0x4CAB57, 0xE55294, 0xE9A010, 0x20242E })
        foreach (int background in new[] { rgb, 0x000000, 0xFFFFFF, 0x7951A4, 0x999999 })
        {
            var surface = TaskbarInk.FromRgb(background);
            double Ratio(Color color)
            {
                var a = ColorContrast.Luminance(color) + 0.05;
                var b = ColorContrast.Luminance(surface) + 0.05;
                return Math.Max(a, b) / Math.Min(a, b);
            }
            var exact = TaskbarInk.FromRgb(rgb);
            var brush = TaskbarInk.DeviceBrush(rgb, automatic, surface, false);
            Assert.True(brush.IsFrozen);
            Assert.True(Ratio(brush.Color) >= 3);
            if (Ratio(exact) >= 3) Assert.Equal(exact, brush.Color);
            Assert.Same(automatic, TaskbarInk.DeviceBrush(rgb, automatic, surface, true));
            Assert.Same(automatic, TaskbarInk.DeviceBrush(null, automatic, surface, false));
        }
    }

    [Fact]
    public void TextAndStateColorsRemainLegibleAcrossGrayAndAccentShades()
    {
        for (int value = 0; value < 256; value++)
        {
            Check((byte)value, (byte)value, (byte)value);
            Check(10, (byte)value, 200);
            Check(180, (byte)value, 20);
        }

        static void Check(byte r, byte g, byte b)
        {
            var ink = TaskbarInk.ForBackground((r << 16) | (g << 8) | b);
            double surface = ColorContrast.Luminance(Color.FromRgb(r, g, b)) + 0.05;
            double Ratio(Color color)
            {
                double text = ColorContrast.Luminance(color) + 0.05;
                return Math.Max(surface, text) / Math.Min(surface, text);
            }
            Assert.True(Ratio(ink.Text) >= 4.5);
            Assert.True(Ratio(ink.Low) >= 4.5);
            Assert.True(Ratio(ink.Critical) >= 4.5);
            Assert.True(Ratio(ink.Charging) >= 3);
            Assert.True(Ratio(ink.Full) >= 3);
        }
    }

    [Theory]
    [InlineData(0x202226, true)]
    [InlineData(0xE1E3E6, false)]
    [InlineData(0x661366, true)]
    [InlineData(0x44DBEE, false)]
    public void HighContrastUsesASingleBlackOrWhiteForeground(int background, bool dark)
    {
        var color = dark ? Colors.White : Colors.Black;
        Assert.Equal(new TaskbarInk(color, color, color, color, color), TaskbarInk.ForBackground(background, true));
    }
}
