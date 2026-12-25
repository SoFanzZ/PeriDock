using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace PeriDock.Desktop.Shell;

// Only the taskbar overlay uses these colors. The application palette remains unchanged.
internal readonly record struct TaskbarInk(Color Text, Color Low, Color Critical, Color Charging, Color Full,
    int? Background = null)
{
    internal static int FallbackBackground()
    {
        try
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Registry.GetValue(key, "SystemUsesLightTheme", null) is 1 ? 0xF2F2F2 : 0x202020;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            return 0x202020;
        }
    }

    internal static TaskbarInk ForBackground(int rgb, bool highContrast = false)
    {
        double background = Luminance(FromRgb(rgb));
        bool dark = Contrast(background, 1) >= Contrast(background, 0);
        var strongest = dark ? Colors.White : Colors.Black;
        if (highContrast) return new(strongest, strongest, strongest, strongest, strongest);

        // Keep the familiar warning colors where possible. With a mid-tone shell accent,
        // move each one towards the contrasting endpoint until the glyph stays legible.
        Color Readable(int lightInk, int darkInk, double target = 4.5) =>
            EnsureContrast(FromRgb(dark ? lightInk : darkInk), background, target);
        return new(Readable(0xFAFBFC, 0x16181B), Readable(0xFFAFAB, 0xB12A23),
            Readable(0xFF9BA7, 0xB01D35), Readable(0x79C7FF, 0x045ACE, 3), Readable(0x69E6AC, 0x007449, 3), rgb);
    }

    // The picker always shows the saved RGB. Adjust only its display on the current surface.
    internal static SolidColorBrush DeviceBrush(int? rgb, SolidColorBrush automatic, Color surface, bool highContrast)
    {
        if (highContrast || rgb is not (>= 0 and <= 0xFFFFFF)) return automatic;
        var brush = new SolidColorBrush(EnsureContrast(FromRgb(rgb.Value), Luminance(surface), 3));
        brush.Freeze();
        return brush;
    }

    private static Color EnsureContrast(Color chosen, double background, double target)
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

    internal static Color FromRgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    internal static double Luminance(Color color)
    {
        static double Linear(double s) => s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        return 0.2126 * Linear(color.R / 255d) + 0.7152 * Linear(color.G / 255d) + 0.0722 * Linear(color.B / 255d);
    }

    private static double Contrast(double a, double b) => (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);

    internal ResourceDictionary CreateResources()
    {
        static SolidColorBrush Brush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        var ink = Brush(Text);
        return new ResourceDictionary
        {
            ["CanvasBrush"] = Brushes.Transparent, ["Rule"] = Brushes.Transparent,
            ["Accent"] = ink, ["Secondary"] = ink, ["Ink"] = ink,
            ["Warning"] = Brush(Low), ["Critical"] = Brush(Critical), ["Bolt"] = Brush(Charging), ["Charging"] = Brush(Full)
        };
    }
}
