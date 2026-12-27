using System.Windows.Media;

namespace PeriDock.Desktop;

internal static class ColorContrast
{
    internal static Color EnsureContrast(Color chosen, double background, double target)
    {
        if (Contrast(background, Luminance(chosen)) >= target) return chosen;
        var strongest = Contrast(background, 1) >= Contrast(background, 0) ? Colors.White : Colors.Black;
        for (int step = 1; step < 10; step++)
        {
            byte Mix(byte channel) => (byte)((channel * (10 - step) + strongest.R * step) / 10);
            var tinted = Color.FromRgb(Mix(chosen.R), Mix(chosen.G), Mix(chosen.B));
            if (Contrast(background, Luminance(tinted)) >= target) return tinted;
        }
        return strongest;
    }

    internal static double Luminance(Color color)
    {
        static double Linear(double s) => s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(color.R / 255d) + 0.7152 * Linear(color.G / 255d) + 0.0722 * Linear(color.B / 255d);
    }

    internal static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
}
