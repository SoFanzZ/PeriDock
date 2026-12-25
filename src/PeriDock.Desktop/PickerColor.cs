using System.Globalization;

namespace PeriDock.Desktop;

// Hue is in degrees. Saturation and value are fractions of the two picker axes.
internal readonly record struct PickerColor(double Hue, double Saturation, double Value)
{
    internal static PickerColor FromRgb(int rgb, double fallbackHue = 0)
    {
        int r = (rgb >> 16) & 255, g = (rgb >> 8) & 255, b = rgb & 255;
        int max = Math.Max(r, Math.Max(g, b));
        int range = max - Math.Min(r, Math.Min(g, b));
        // Gray has no unique hue. Keep the slider where the user left it.
        if (range == 0) return new(Math.Clamp(fallbackHue, 0, 360), 0, max / 255d);
        double hue = max == r ? 60d * (g - b) / range :
            max == g ? 120 + 60d * (b - r) / range : 240 + 60d * (r - g) / range;
        return new(hue < 0 ? hue + 360 : hue, (double)range / max, max / 255d);
    }

    internal int ToRgb()
    {
        double sector = Math.Clamp(Hue, 0, 360) / 60;
        double high = Math.Clamp(Value, 0, 1);
        double range = high * Math.Clamp(Saturation, 0, 1);
        double low = high - range;
        double mid = high - range * Math.Abs(sector % 2 - 1);
        static int Channel(double value) => (int)Math.Round(value * 255, MidpointRounding.AwayFromZero);
        int hi = Channel(high), lo = Channel(low), x = Channel(mid);
        var (r, g, b) = (int)sector switch
        {
            1 => (x, hi, lo),
            2 => (lo, hi, x),
            3 => (lo, x, hi),
            4 => (x, lo, hi),
            5 => (hi, lo, x),
            _ => (hi, x, lo)
        };
        return (r << 16) | (g << 8) | b;
    }

    internal static bool TryParseHex(string text, out int rgb)
    {
        var hex = text.AsSpan().Trim();
        if (!hex.IsEmpty && hex[0] == '#') hex = hex[1..];
        rgb = 0;
        return hex.Length == 6 && !hex.Contains('\0') &&
            int.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
    }
}
