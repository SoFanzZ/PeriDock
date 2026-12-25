using System.Windows.Media;
using PeriDock.Desktop.Shell;

namespace PeriDock.Windows.Tests;

public sealed class TaskbarInkTests
{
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
            double surface = TaskbarInk.Luminance(Color.FromRgb(r, g, b)) + 0.05;
            double Ratio(Color color)
            {
                double text = TaskbarInk.Luminance(color) + 0.05;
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
