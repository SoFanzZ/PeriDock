using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop;

public partial class TaskbarColorPicker : System.Windows.Controls.UserControl
{
    private static readonly (int Rgb, string Name)[] Choices =
    [
        (0x0EA5E9, "天蓝"), (0x386AF1, "靛蓝"), (0x9258ED, "紫藤"), (0xE55294, "玫粉"),
        (0xF36D47, "珊瑚橙"), (0xE9A010, "琥珀"), (0x4CAB57, "草绿"), (0x0CA994, "湖绿")
    ];
    private static readonly DependencyProperty SelectedRgbProperty = DependencyProperty.Register(
        "SelectedRgb", typeof(int?), typeof(TaskbarColorPicker),
        new PropertyMetadata(null, (d, e) => ((TaskbarColorPicker)d).Refresh((int?)e.NewValue)));
    private Window? owner;

    public TaskbarColorPicker()
    {
        InitializeComponent();
        SetBinding(SelectedRgbProperty, new Binding(nameof(DeviceRow.TaskbarColor)) { Mode = BindingMode.OneWay });
        DataContextChanged += (_, _) => ColorPopup.IsOpen = false;
        IsVisibleChanged += (_, _) => { if (!IsVisible) ColorPopup.IsOpen = false; };
        Unloaded += (_, _) => ColorPopup.IsOpen = false;
    }

    private static SolidColorBrush Swatch(int rgb)
    {
        var brush = new SolidColorBrush(TaskbarInk.FromRgb(rgb));
        brush.Freeze();
        return brush;
    }

    private void Refresh(int? rgb)
    {
        if (rgb is int value) CurrentDot.Fill = Swatch(value);
        else CurrentDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Accent");
        AutoHalf.Visibility = rgb == null ? Visibility.Visible : Visibility.Collapsed;
        CurrentLabel.Text = rgb == null ? "自动" : $"#{rgb:X6}";
        foreach (Button button in Presets.Children)
            button.BorderBrush = Equals(button.Tag, rgb) ? button.Background : Brushes.Transparent;
    }

    internal void PreparePalette()
    {
        if (Presets.Children.Count != 0) return;
        foreach (var (rgb, name) in Choices)
        {
            var button = new Button { Tag = rgb, ToolTip = $"{name}  #{rgb:X6}",
                Background = Swatch(rgb), Style = (Style)Resources["Swatch"] };
            AutomationProperties.SetName(button, name);
            button.Click += OnPreset;
            Presets.Children.Add(button);
        }
        Refresh((int?)GetValue(SelectedRgbProperty));
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DeviceRow) return;
        PreparePalette();
        ColorPopup.IsOpen = !ColorPopup.IsOpen;
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        owner = Window.GetWindow(this);
        if (owner != null)
        {
            owner.Deactivated += OnOwnerChanged;
            owner.LocationChanged += OnOwnerChanged;
        }
        var rgb = GetValue(SelectedRgbProperty);
        var selected = Presets.Children.OfType<Button>().FirstOrDefault(button => Equals(button.Tag, rgb));
        (selected ?? (rgb == null ? ResetColor : CustomColor)).Focus();
    }

    private void OnOwnerChanged(object? sender, EventArgs e) => ColorPopup.IsOpen = false;

    private void OnClosed(object? sender, EventArgs e)
    {
        if (owner == null) return;
        owner.Deactivated -= OnOwnerChanged;
        owner.LocationChanged -= OnOwnerChanged;
        owner = null;
    }

    private void CloseAndFocus()
    {
        ColorPopup.IsOpen = false;
        if (IsVisible) ColorButton.Focus();
    }

    private void OnPopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseAndFocus();
    }

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int rgb }) Choose(rgb);
    }
    private void OnReset(object sender, RoutedEventArgs e) => Choose(null);

    private void Choose(int? rgb)
    {
        CloseAndFocus();
        if (DataContext is DeviceRow row && row.TaskbarColor != rgb) row.TaskbarColor = rgb;
    }

    private sealed class DialogOwner(nint handle) : Forms.IWin32Window
    {
        public nint Handle { get; } = handle;
    }

    internal void ChooseCustom(Func<Color, int?> select)
    {
        CloseAndFocus();
        if (DataContext is not DeviceRow row) return;
        var current = (CurrentDot.Fill as SolidColorBrush)?.Color ?? Colors.DeepSkyBlue;
        // A refresh can replace the row while the native modal dialog is running.
        if (select(current) is int rgb && ReferenceEquals(DataContext, row)) Choose(rgb);
    }

    private void OnCustom(object sender, RoutedEventArgs e) => ChooseCustom(SelectColor);

    private int? SelectColor(Color color)
    {
        if (Window.GetWindow(this) is not { IsVisible: true } window) return null;
        try
        {
            using var dialog = new Forms.ColorDialog
            {
                AnyColor = true, FullOpen = true, SolidColorOnly = true,
                Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B)
            };
            var parent = new DialogOwner(new WindowInteropHelper(window).Handle);
            return dialog.ShowDialog(parent) == Forms.DialogResult.OK && IsVisible
                ? dialog.Color.ToArgb() & 0xFFFFFF : null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.ExternalException
            or System.Security.SecurityException)
        {
            if (window.IsVisible) MessageBox.Show(window, "无法打开 Windows 选色器。可以先选择预设颜色。",
                "任务栏颜色", MessageBoxButton.OK, MessageBoxImage.Information);
            return null;
        }
    }
}
