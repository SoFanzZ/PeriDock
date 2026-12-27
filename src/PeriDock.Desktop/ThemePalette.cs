using System.Windows;
using System.Windows.Media;
using PeriDock.Application;

namespace PeriDock.Desktop;

// The serialized value is just a stable identifier. No XAML, file path or brush
// definition is ever loaded from a user's settings.
public sealed class ThemePalette
{
    public static IReadOnlyList<ThemePalette> All { get; } = Array.AsReadOnly<ThemePalette>(
    [
        new(ColorTheme.Jade, "松石青", "#00725F", "#E0F4EE", "#F3F8F7", "#193934", "#536C68", "#D7E6E2", "#A7C5BD"),
        new(ColorTheme.Graphite, "曜石黑", "#DEE5F2", "#353E50", "#15171C", "#F3F5F9", "#B0B9C8", "#363B46", "#636D80"),
        new(ColorTheme.Iris, "雾藤紫", "#6D46AE", "#F0E8FC", "#F7F4FC", "#312745", "#6A5D7B", "#E5DCF2", "#C0ACDF"),
        new(ColorTheme.Chestnut, "灰原棕", "#854F39", "#F6E8DE", "#F9F5F0", "#412E28", "#765E53", "#E9DBCE", "#CFAF9B"),
        new(ColorTheme.Ocean, "海盐蓝", "#235FAB", "#E2EFFF", "#F2F6FC", "#1A3352", "#546980", "#D8E3F3", "#A5BFDE"),
        new(ColorTheme.Rose, "蔷薇粉", "#A43565", "#FCE7F0", "#FCF4F7", "#472739", "#78596B", "#EFDCE5", "#D8ACBF")
    ]);

    public static ThemePalette For(ColorTheme id) => All.FirstOrDefault(p => p.Id == id) ?? All[0];
    public ColorTheme Id { get; }
    public string Name { get; }
    public SolidColorBrush Swatch { get; }
    internal System.Drawing.Color TrayColor { get; }
    internal bool HighContrast { get; }
    private readonly Dictionary<string, SolidColorBrush> brushes;

    private ThemePalette(ColorTheme id, string name, string accent, string soft, string canvas,
        string ink, string secondary, string rule, string edge)
    {
        Id = id;
        Name = name;
        bool dark = id == ColorTheme.Graphite;
        var primary = Brush(dark ? "#323947" : accent);
        Swatch = primary;
        TrayColor = System.Drawing.Color.FromArgb(primary.Color.R, primary.Color.G, primary.Color.B);
        brushes = new()
        {
            ["CanvasBrush"] = Brush(canvas), ["Surface"] = Brush(dark ? "#22252D" : "#FFFFFF"),
            ["Ink"] = Brush(ink), ["Secondary"] = Brush(secondary), ["Rule"] = Brush(rule),
            ["Edge"] = Brush(edge), ["Accent"] = Brush(accent), ["AccentSoft"] = Brush(soft),
            ["OnAccent"] = Brush(dark ? "#192030" : "#FFFFFF"),
            ["NeutralSoft"] = Brush(dark ? "#323641" : "#EEF1F5"),
            ["NeutralInk"] = Brush(dark ? "#C2CAD8" : "#526173"),
            ["Charging"] = Brush(dark ? "#5CE3A9" : "#07845A"),
            ["Bolt"] = Brush(dark ? "#79C7FF" : "#045ACE"),
            ["LowPower"] = Brush(dark ? "#FFAFAB" : "#B12A23"),
            ["Warning"] = Brush(dark ? "#FFC17C" : "#954803"),
            ["WarningSoft"] = Brush(dark ? "#4D331E" : "#FFF0DB"),
            ["Critical"] = Brush(dark ? "#FF9EA7" : "#AF2339"),
            ["CriticalSoft"] = Brush(dark ? "#532C35" : "#FFE9ED")
        };
    }

    internal ThemePalette(ThemePalette choice, ContrastColors system)
    {
        Id = choice.Id;
        Name = choice.Name;
        Swatch = choice.Swatch;
        TrayColor = choice.TrayColor;
        HighContrast = true;
        brushes = system.CreateBrushes();
    }

    private static SolidColorBrush Brush(string hex) => Brush((Color)ColorConverter.ConvertFromString(hex));

    internal static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal System.Drawing.Color DrawingColor(string key)
    {
        var color = brushes[key].Color;
        return System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
    }

    internal ResourceDictionary CreateResources()
    {
        var resources = new ResourceDictionary();
        foreach (var (key, value) in brushes) resources.Add(key, value);
        return resources;
    }
}
