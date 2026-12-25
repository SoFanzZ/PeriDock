using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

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
    private DeviceRow? editing;
    internal TaskbarColorEditor? Editor => EditorHost.Child as TaskbarColorEditor;

    public TaskbarColorPicker()
    {
        InitializeComponent();
        SetBinding(SelectedRgbProperty, new Binding(nameof(DeviceRow.TaskbarColor)) { Mode = BindingMode.OneWay });
        DataContextChanged += (_, _) => Dismiss();
        IsVisibleChanged += (_, _) => { if (!IsVisible) Dismiss(); };
        Unloaded += (_, _) => Dismiss();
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
        Highlight(rgb);
    }

    private void Highlight(int? rgb)
    {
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

    private void OnOwnerChanged(object? sender, EventArgs e) => Dismiss();

    private void OnClosed(object? sender, EventArgs e)
    {
        EndEdit();
        if (owner == null) return;
        owner.Deactivated -= OnOwnerChanged;
        owner.LocationChanged -= OnOwnerChanged;
        owner = null;
    }

    private void Dismiss()
    {
        EndEdit();
        ColorPopup.IsOpen = false;
    }

    private void CloseAndFocus()
    {
        Dismiss();
        if (IsVisible) ColorButton.Focus();
    }

    private void OnPopupKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is not Button && Editor != null)
        {
            e.Handled = true;
            ApplyDraft();
            return;
        }
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        CloseAndFocus();
    }

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int rgb }) return;
        if (Editor is { } editor) editor.SelectRgb(rgb);
        else Choose(rgb);
    }
    private void OnReset(object sender, RoutedEventArgs e) => Choose(null);

    private void Choose(int? rgb)
    {
        var row = DataContext as DeviceRow;
        CloseAndFocus();
        if (row != null && ReferenceEquals(DataContext, row) && row.TaskbarColor != rgb) row.TaskbarColor = rgb;
    }

    private void OnCustom(object sender, RoutedEventArgs e)
    {
        if (DataContext is not DeviceRow row || Editor != null) return;
        editing = row;
        var editor = new TaskbarColorEditor();
        EditorHost.Child = editor;
        PaletteActions.Visibility = CurrentLabel.Visibility = Visibility.Collapsed;
        EditActions.Visibility = Comparison.Visibility = Visibility.Visible;
        editor.DraftChanged += PreviewDraft;
        editor.PickingChanged += OnPickingChanged;
        DraftDot.Fill = editor.Preview;
        var seed = (CurrentDot.Fill as SolidColorBrush)?.Color ?? Colors.DeepSkyBlue;
        editor.SelectRgb(row.TaskbarColor ?? ((seed.R << 16) | (seed.G << 8) | seed.B));
        editor.Spectrum.Focus();
    }

    // Transfer capture to the active axis before a drag, then restore the popup's
    // outside-click handling on release, including a lost capture.
    private void OnPickingChanged(bool picking) => ColorPopup.StaysOpen = picking;

    private void PreviewDraft()
    {
        if (Editor is not { } editor) return;
        bool valid = editor.Error == null;
        if (ApplyColor.IsEnabled != valid)
        {
            Heading.SetResourceReference(TextBlock.ForegroundProperty, valid ? "Ink" : "Critical");
            ApplyColor.IsEnabled = valid;
        }
        Heading.Text = editor.Error ?? "图标与电量条";
        if (editor.Draft is not int rgb) return;
        DraftDot.ToolTip = $"新颜色  #{rgb:X6}";
        Highlight(rgb);
    }

    private void OnApply(object sender, RoutedEventArgs e) => ApplyDraft();

    private void ApplyDraft()
    {
        if (Editor?.Draft is int rgb && editing != null && ReferenceEquals(editing, DataContext)) Choose(rgb);
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        EndEdit();
        CustomColor.Focus();
    }

    private void EndEdit()
    {
        if (Editor is not { } editor) return;
        editing = null;
        editor.DraftChanged -= PreviewDraft;
        editor.PickingChanged -= OnPickingChanged;
        editor.ReleasePointer();
        ColorPopup.StaysOpen = false;
        DraftDot.Fill = null;
        ApplyColor.IsEnabled = true;
        EditorHost.Child = null;
        EditActions.Visibility = Comparison.Visibility = Visibility.Collapsed;
        PaletteActions.Visibility = CurrentLabel.Visibility = Visibility.Visible;
        Heading.Text = "图标与电量条";
        Heading.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        Highlight((int?)GetValue(SelectedRgbProperty));
    }
}
