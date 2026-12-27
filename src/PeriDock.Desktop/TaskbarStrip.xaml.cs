using System.ComponentModel;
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
    private readonly TaskbarLabels labels = new();
    private ThemePalette? appliedPalette;
    private TaskbarInk? appliedInk;

    public TaskbarStrip()
    {
        InitializeComponent();
        Counter.Width = TaskbarLayout.CounterWidth;
    }

    internal void Display(IReadOnlyList<TaskbarDevice> devices, TaskbarPlacement placement, ThemePalette palette,
        TaskbarInk? ink = null)
    {
        var names = labels.Resolve(devices);
        var remainder = placement.Remainder(devices);
        var tiles = new Tile[placement.VisibleCount];
        for (int i = 0; i < tiles.Length; i++)
        {
            tiles[i] = new(devices[i], names[i], placement, i > 0, remainder);
        }
        // The host HWND may still have its previous width as devices reconnect. Give the
        // items panel the full target width now, before Explorer placement resizes the host.
        SetColors(palette, ink, tiles);
        Tiles.Width = tiles.Sum(t => t.Width);
        Tiles.ItemsSource = tiles;
        int remaining = devices.Count - tiles.Length;
        var lowest = remainder?.Lowest ?? TaskbarDevices.OverflowMinimum(devices, tiles.Length);
        bool warning = lowest?.Warning == true;
        var count = remaining > 99 ? "99+" : $"+{remaining}";
        Counter.Width = placement.CounterSize;
        string label = placement.CounterSize >= TaskbarLayout.NamedCounter ? (warning ? "低电 " : "最低 ") : "";
        Counter.Text = placement.ShowPercentage && placement.CounterSize >= TaskbarLayout.ValueCounter && lowest?.Percent != null
            ? $"{count} · {label}{lowest.Percent}%" : (warning ? "! " : "") + count;
        Counter.SetResourceReference(ForegroundProperty, warning ? "Critical" : "Accent");
        System.Windows.Automation.AutomationProperties.SetName(Counter,
            $"另有 {remaining} 台设备" + (warning ? "，其中有设备电量偏低" : ""));
        Counter.Visibility = remaining > 0 && !placement.InlineOverflow ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void ApplyStyle(ThemePalette palette, TaskbarInk? ink) =>
        SetColors(palette, ink, Tiles.ItemsSource as Tile[] ?? []);

    private void SetColors(ThemePalette palette, TaskbarInk? ink, Tile[] tiles)
    {
        if (appliedPalette != palette || appliedInk != ink)
        {
            var colors = ink?.CreateResources() ?? palette.CreateResources();
            if (ink == null) colors["Warning"] = colors["LowPower"];
            Resources = colors;
            appliedPalette = palette;
            appliedInk = ink;
        }
        var automatic = (SolidColorBrush)Resources["Accent"];
        var surface = ink?.Background is int rgb ? TaskbarInk.FromRgb(rgb) : ((SolidColorBrush)Resources["CanvasBrush"]).Color;
        bool highContrast = palette.HighContrast || ink is { Background: null } || SystemParameters.HighContrast;
        foreach (var tile in tiles)
            tile.Accent = tile.Device.WaitingForLink ? (SolidColorBrush)Resources["Secondary"] :
                TaskbarInk.DeviceBrush(tile.Device.TaskbarColor, automatic, surface, highContrast);
    }

    private sealed record Tile(TaskbarDevice Device, string ShortName, TaskbarPlacement Layout, bool Divider,
        TaskbarRemainder? Remainder) : INotifyPropertyChanged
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
        private bool Measured => Device.Percent != null;
        public double Fraction => (Device.Percent ?? 0) / 100d;
        private bool Compact => Layout.Compact;
        private bool Marked => Device.Charging || Device.Full || Warning;
        public bool Ring => Measured && Layout.Style == TaskbarStyle.Ring;
        public bool Bar => Measured && !Ring;
        public bool ShowPercentage => Layout.ShowPercentage;
        public double TileOpacity => Device.WaitingForLink && !SystemParameters.HighContrast ? 0.68 : 1;
        public bool ShowValue => !Device.ChargeOnly && (ShowPercentage || !Measured);
        public bool HasReading => Bar || ShowValue;
        public Orientation ReadingDirection => ShowValue ? Orientation.Horizontal : Orientation.Vertical;
        public Geometry Arc { get; } = Layout.Style == TaskbarStyle.Ring && Device.Percent is int percent
            ? TaskbarRing.Arc(percent) : Geometry.Empty;
        public PenLineCap ArcCap => TaskbarRing.Cap(Device.Percent ?? 0);

        // Keep the symbol centered when percentages are off. An indicator can use
        // the nine free pixels on its right without shifting the center of the ring.
        public Thickness StatusBalance => !ShowValue && Marked ? new(9, 0, 0, 0) : default;
        public Thickness MarkGap => !Marked ? default : new(!ShowPercentage || Device.Full || Compact ? 2 : 3, 0, 0, 0);
        public double MarkWidth => Marked && !ShowPercentage ? 7 : double.NaN;
        public int BoltWidth => ShowPercentage && !Compact ? 8 : 7;
        public int TickWidth => ShowPercentage ? Compact ? 8 : 9 : 7;
        public int MeterWidth => !Measured && !ShowPercentage ? (Compact ? 12 : 14) : !ShowPercentage ? (Compact ? 20 : 24)
            : Compact ? (Marked ? 26 : 29) : (Marked ? 29 : 32);
        public Thickness ReadingGap => !ShowPercentage ? (Measured ? default : new(2, 0, 0, 0)) :
            new(Compact ? (Marked ? 3 : 5) : (Marked ? 4 : 6), 0, 0, 0);
        public string Glyph => DeviceRow.GlyphFor(Device.DisplayIcon);
        public double GlyphStroke => Ring ? Device.DisplayIcon == DeviceIcon.Keyboard ? 2 : 2.15 : 1.9;
        public string Value => Device.WaitingForLink ? "–" :
            ShowPercentage ? DeviceRow.FormatValue(Device).Replace(" V", "V", StringComparison.Ordinal) :
        Measured || Device.ChargeOnly ? "" : Device.Tier is { } tier ? DeviceRow.CompactTier(tier) : "V";
        public string AccessibleName => $"{Device.Title} {DeviceRow.FormatValue(Device)}，{TaskbarDetail.Status(Device)}" +
            (Remainder is { } other ? $"，另有 {other.Count} 台，{other.Lowest.Title} {TaskbarDetail.RemainderValue(other.Lowest)}" : "");
        public bool Warning => Device.Warning;
        public bool CriticalWarning => Device.CriticalWarning;
        public bool OtherWarning => Device.OtherWarning != null;
        public bool OverflowWarning => Remainder?.Lowest.Warning == true;
        public bool Labelled => ShortName.Length != 0;
        public int Width => Layout.ItemWidth;
        public int Height => Compact ? 24 : 32;
        public int LabelHeight => Compact && (Ring || !ShowPercentage) ? 8 : 11;
        public int IconWidth => !Measured && !ShowPercentage ? (Compact ? 15 : 18) : Ring ? (Compact ? 22 : 28) : !ShowPercentage ? (Compact ? 18 : 20)
            : Compact ? (Marked ? 16 : 18) : (Marked ? 18 : 21);
        public int FrameSize => !Labelled ? IconWidth : Ring ? Height - LabelHeight
            : Compact ? (ShowPercentage ? 13 : 12) : 16;
        public double IconSize => Ring ? FrameSize * (Device.DisplayIcon == DeviceIcon.Mouse ? 0.60 : 0.58) : FrameSize;
        public int FontSize => Compact ? 12 : 13;
    }
}
