using System.Windows;
using System.Windows.Media;

namespace PeriDock.Desktop;

// Only a snapshot of the active desktop palette. Never serialize system colors
// into a user's chosen theme or store a per-device override derived from them.
internal readonly record struct ContrastColors(Color Window, Color Text, Color Link, Color Highlight)
{
    internal static ContrastColors? Current => SystemParameters.HighContrast
        ? new(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HotTrackColor,
            SystemColors.HighlightColor) : null;

    private static Color Mix(Color background, Color ink, int percent)
    {
        byte Blend(byte a, byte b) => (byte)((a * (100 - percent) + b * percent) / 100);
        return Color.FromRgb(Blend(background.R, ink.R), Blend(background.G, ink.G), Blend(background.B, ink.B));
    }

    internal Dictionary<string, SolidColorBrush> CreateBrushes()
    {
        Color surface = Window;
        double background = ColorContrast.Luminance(surface);
        Color Readable(Color color, double target = 4.5) => ColorContrast.EnsureContrast(color, background, target);
        Color text = Readable(Text), accent = Readable(Link), warning = Readable(Highlight);
        Color tint = surface;
        for (int amount = 14; amount > 0; amount -= 2)
        {
            Color candidate = Mix(surface, text, amount);
            double light = ColorContrast.Luminance(candidate);
            bool Legible(Color color) => ColorContrast.Contrast(light, ColorContrast.Luminance(color)) >= 4.5;
            if (!Legible(text) || !Legible(accent) || !Legible(warning)) continue;
            tint = candidate;
            break;
        }

        var paper = ThemePalette.Brush(surface);
        var soft = ThemePalette.Brush(tint);
        var ink = ThemePalette.Brush(text);
        var mark = ThemePalette.Brush(accent);
        var alert = ThemePalette.Brush(warning);
        return new()
        {
            ["CanvasBrush"] = paper, ["Surface"] = paper, ["OnAccent"] = paper,
            ["Ink"] = ink, ["Secondary"] = ink, ["NeutralInk"] = ink,
            ["Accent"] = mark, ["Charging"] = mark, ["Bolt"] = mark,
            ["Warning"] = alert, ["Critical"] = alert, ["LowPower"] = alert,
            ["AccentSoft"] = soft, ["NeutralSoft"] = soft, ["WarningSoft"] = soft, ["CriticalSoft"] = soft,
            ["Rule"] = ThemePalette.Brush(Mix(surface, text, 42)),
            ["Edge"] = ThemePalette.Brush(Readable(Mix(surface, text, 70), 3))
        };
    }
}
