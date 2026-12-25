using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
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

    internal void Display(IReadOnlyList<TaskbarDevice> devices, TaskbarPlacement placement, ThemePalette palette,
        TaskbarInk? ink = null)
    {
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
        // The host HWND may still have its previous width as devices reconnect. Give the
        // items panel the full target width now, before Explorer placement resizes the host.
        SetColors(palette, ink, tiles);
        Tiles.Width = tiles.Sum(t => t.Width);
        Tiles.ItemsSource = tiles;
        int remaining = devices.Count - tiles.Length;
        bool warning = TaskbarDevices.OverflowWarning(devices, tiles.Length);
        Counter.Text = (warning ? "! " : "") + (remaining > 99 ? "99+" : $"+{remaining}");
        Counter.SetResourceReference(ForegroundProperty, warning ? "Critical" : "Accent");
        System.Windows.Automation.AutomationProperties.SetName(Counter,
            $"另有 {remaining} 台设备" + (warning ? "，其中有设备电量偏低" : ""));
        Counter.Visibility = remaining > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ApplyStyle(ThemePalette palette, TaskbarInk? ink) =>
        SetColors(palette, ink, Tiles.ItemsSource as Tile[] ?? []);

    private void SetColors(ThemePalette palette, TaskbarInk? ink, Tile[] tiles)
    {
        var colors = ink?.CreateResources() ?? palette.CreateResources();
        if (ink == null) colors["Warning"] = colors["LowPower"];
        Resources = colors;
        var automatic = (SolidColorBrush)colors["Accent"];
        var surface = ink?.Background is int rgb ? TaskbarInk.FromRgb(rgb) : ((SolidColorBrush)colors["CanvasBrush"]).Color;
        bool highContrast = ink is { Background: null } || SystemParameters.HighContrast;
        foreach (var tile in tiles)
            tile.Accent = TaskbarInk.DeviceBrush(tile.Device.TaskbarColor, automatic, surface, highContrast);
    }

    private static string Abbreviate(string title)
    {
        var value = new StringInfo(title.Trim());
        if (value.LengthInTextElements == 0) return "";
        return value.SubstringByTextElements(0, Math.Min(title.All(char.IsAscii) ? 3 : 2, value.LengthInTextElements));
    }

    private sealed record Tile(TaskbarDevice Device, string ShortName, bool Compact, bool Divider) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public SolidColorBrush Accent
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                PropertyChanged?.Invoke(this, new(nameof(Accent)));
            }
        } = Brushes.Transparent;
        public double Fraction => Device.Percent / 100d;
        // Stay inside the shell hit area. Reserve the symbol's space explicitly so
        // switching between 9%, 99% and 100% never rescales the icon or the meter.
        private bool Marked => Device.Charging || Device.Full || Warning;
        public int MeterWidth => Compact ? (Marked ? 26 : 29) : (Marked ? 29 : 32);
        public Thickness ReadingGap => new(Compact ? (Marked ? 3 : 5) : (Marked ? 4 : 6), 0, 0, 0);
        public string Glyph => DeviceRow.GlyphFor(Device.Kind);
        public string Value => $"{Device.Percent}%";
        public string AccessibleName => $"{Device.Title} {Value}，{TaskbarDetail.Status(Device)}";
        public bool Warning => Device.Warning;
        public bool Labelled => ShortName.Length != 0;
        public int Width => Compact ? TaskbarLayout.CompactWidth : TaskbarLayout.TileWidth;
        public int Height => Compact ? 24 : 32;
        public int IconWidth => Compact ? (Marked ? 16 : 18) : (Marked ? 18 : 21);
        public int IconSize => Labelled ? Compact ? 13 : 16 : IconWidth;
        public int FontSize => Compact ? 12 : 13;
    }
}
