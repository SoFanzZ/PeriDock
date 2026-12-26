using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PeriDock.Application;
using PeriDock.Core;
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
            tiles[i] = new(device, name, placement, i > 0);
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

    private sealed record Tile(TaskbarDevice Device, string ShortName, TaskbarPlacement Layout, bool Divider) : INotifyPropertyChanged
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
        private bool Compact => Layout.Compact;
        private bool Marked => Device.Charging || Device.Full || Warning;
        public bool Ring => Layout.Style == TaskbarStyle.Ring;
        public bool Bar => !Ring;
        public bool ShowPercentage => Layout.ShowPercentage;
        public bool HasReading => Bar || ShowPercentage;
        public Orientation ReadingDirection => ShowPercentage ? Orientation.Horizontal : Orientation.Vertical;
        public Geometry Arc { get; } = Layout.Style == TaskbarStyle.Ring
            ? TaskbarRing.Arc(Device.Percent) : Geometry.Empty;
        public PenLineCap ArcCap => TaskbarRing.Cap(Device.Percent);

        // Keep the symbol centered when percentages are off. An indicator can use
        // the nine free pixels on its right without shifting the center of the ring.
        public Thickness StatusBalance => !ShowPercentage && Marked ? new(9, 0, 0, 0) : default;
        public Thickness MarkGap => !Marked ? default : new(!ShowPercentage || Device.Full ? 2 : 3, 0, 0, 0);
        public double MarkWidth => Marked && !ShowPercentage ? 7 : double.NaN;
        public int BoltWidth => ShowPercentage ? 8 : 7;
        public int TickWidth => ShowPercentage ? 9 : 7;
        public int MeterWidth => !ShowPercentage ? (Compact ? 20 : 24)
            : Compact ? (Marked ? 26 : 29) : (Marked ? 29 : 32);
        public Thickness ReadingGap => !ShowPercentage ? default :
            new(Compact ? (Marked ? 3 : 5) : (Marked ? 4 : 6), 0, 0, 0);
        public string Glyph => DeviceRow.GlyphFor(Device.Kind);
        public double GlyphStroke => Ring ? Device.Kind == DeviceKind.Keyboard ? 2 : 2.15 : 1.9;
        public string Value => ShowPercentage ? $"{Device.Percent}%" : "";
        public string AccessibleName => $"{Device.Title} {Device.Percent}%，{TaskbarDetail.Status(Device)}";
        public bool Warning => Device.Warning;
        public bool Labelled => ShortName.Length != 0;
        public int Width => Layout.ItemWidth;
        public int Height => Compact ? 24 : 32;
        public int LabelHeight => Compact && (Ring || !ShowPercentage) ? 8 : 11;
        public int IconWidth => Ring ? (Compact ? 22 : 28) : !ShowPercentage ? (Compact ? 18 : 20)
            : Compact ? (Marked ? 16 : 18) : (Marked ? 18 : 21);
        public int FrameSize => !Labelled ? IconWidth : Ring ? Height - LabelHeight
            : Compact ? (ShowPercentage ? 13 : 12) : 16;
        public double IconSize => Ring ? FrameSize * (Device.Kind == DeviceKind.Mouse ? 0.60 : 0.58) : FrameSize;
        public int FontSize => Compact ? 12 : 13;
    }
}
