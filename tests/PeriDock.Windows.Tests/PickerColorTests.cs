using PeriDock.Desktop;

namespace PeriDock.Windows.Tests;

public sealed class PickerColorTests
{
    [Theory]
    [InlineData(0, 0xFF0000)]
    [InlineData(30, 0xFF8000)]
    [InlineData(60, 0xFFFF00)]
    [InlineData(120, 0x00FF00)]
    [InlineData(180, 0x00FFFF)]
    [InlineData(240, 0x0000FF)]
    [InlineData(300, 0xFF00FF)]
    [InlineData(330, 0xFF0080)]
    [InlineData(360, 0xFF0000)]
    public void HueStripIncludesBothRedEndpoints(int hue, int rgb)
    {
        Assert.Equal(rgb, new PickerColor(hue, 1, 1).ToRgb());
        var color = PickerColor.FromRgb(rgb);
        Assert.InRange(Math.Abs(color.Hue - hue % 360), 0, 0.12);
        Assert.Equal(1d, color.Saturation);
        Assert.Equal(1d, color.Value);
    }

    [Fact]
    public void GrayPreservesSliderPositionEvenAtBlackAndWhite()
    {
        for (int channel = 0; channel <= 255; channel++)
        {
            int rgb = channel * 0x010101;
            var color = PickerColor.FromRgb(rgb, 277);
            Assert.Equal(new PickerColor(277, 0, channel / 255d), color);
            Assert.Equal(rgb, color.ToRgb());
        }
        Assert.Equal(0x804040, new PickerColor(0, 0.5, 0.5).ToRgb());
        Assert.Equal(0, new PickerColor(200, 1, 0).ToRgb());
        Assert.Equal(0xFFFFFF, new PickerColor(200, 0, 1).ToRgb());
    }

    [Fact]
    public void RgbRoundTripsAcrossTheCube()
    {
        int[] levels = [0, 1, 13, 55, 127, 128, 176, 211, 254, 255];
        foreach (int r in levels)
        foreach (int g in levels)
        foreach (int b in levels)
        {
            int rgb = (r << 16) | (g << 8) | b;
            Assert.Equal(rgb, PickerColor.FromRgb(rgb).ToRgb());
        }
    }

    [Theory]
    [InlineData("  #0ea5E9 ", 0x0EA5E9)]
    [InlineData("000000", 0)]
    [InlineData("FFFFFF", 0xFFFFFF)]
    public void AcceptsSixHexDigits(string text, int rgb)
    {
        Assert.True(PickerColor.TryParseHex(text, out int actual));
        Assert.Equal(rgb, actual);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#ABC")]
    [InlineData("#11223344")]
    [InlineData("# ABCDE")]
    [InlineData("##20304")]
    [InlineData("0x00ff")]
    [InlineData("12345g")]
    [InlineData("12345\0")]
    public void RejectsIncompleteOrMalformedInput(string text)
    {
        Assert.False(PickerColor.TryParseHex(text, out _));
    }
}
