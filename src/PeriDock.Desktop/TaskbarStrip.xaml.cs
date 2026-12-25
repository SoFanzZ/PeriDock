using System.Globalization;
using System.Windows;
using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class TaskbarStrip : System.Windows.Controls.UserControl
{
    public TaskbarStrip()
    {
        InitializeComponent();
        Counter.Width = TaskbarLayout.CounterWidth;
    }

    internal void Display(IReadOnlyList<TaskbarDevice> devices, TaskbarPlacement placement, ThemePalette palette)
    {
        Resources = palette.CreateResources();
        var names = devices.Select(d => Abbreviate(d.Title)).ToArray();
        var kinds = devices.CountBy(d => d.Kind).ToDictionary();
        var duplicates = names.CountBy(n => n).ToDictionary();
        var tiles = new Tile[placement.VisibleCount];
        for (int i = 0; i < tiles.Length; i++)
        {
            var device = devices[i];
            // Only disambiguate repeated device types. A single mouse or keyboard needs no label.
            var name = kinds[device.Kind] > 1 ? names[i] : "";
            if (name.Length > 0 && duplicates[name] > 1) name = $"#{i + 1}";
            tiles[i] = new(device, name, placement.Compact, i > 0);
        }
        Tiles.ItemsSource = tiles;
        int remaining = devices.Count - tiles.Length;
        Counter.Text = $"+{remaining}";
        Counter.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string Abbreviate(string title)
    {
        var value = new StringInfo(title.Trim());
        if (value.LengthInTextElements == 0) return "";
        return value.SubstringByTextElements(0, Math.Min(title.All(char.IsAscii) ? 3 : 2, value.LengthInTextElements));
    }

    private sealed record Tile(TaskbarDevice Device, string ShortName, bool Compact, bool Divider)
    {
        public string Glyph => DeviceRow.GlyphFor(Device.Kind);
        public string Value => $"{Device.Percent}%";
        public string AccessibleName => $"{Device.Title} {Value}" + (Device.Charging ? " 充电中" : "");
        public bool Labelled => ShortName.Length != 0;
        public int Width => Compact ? TaskbarLayout.CompactWidth : TaskbarLayout.TileWidth;
        public int Height => Compact ? 24 : 32;
        public int IconWidth => Labelled ? Compact ? 21 : 24 : IconSize;
        public int IconSize => Labelled ? Compact ? 12 : 15 : Compact ? 16 : 19;
        public int FontSize => Compact ? 12 : 13;
    }
}
