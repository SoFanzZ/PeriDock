using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PeriDock.Desktop.Shell;

namespace PeriDock.Desktop;

// The editor owns only the draft. Moving the pointer never triggers device or settings writes.
public partial class TaskbarColorEditor : UserControl
{
    private PickerColor color;
    private bool updating;
    private readonly TranslateTransform colorOffset = new();
    private readonly TranslateTransform hueOffset = new();
    private readonly SolidColorBrush hueBrush = new();
    internal SolidColorBrush Preview { get; } = new();
    internal event Action? DraftChanged;
    internal event Action<bool>? PickingChanged;
    internal string? Error { get; private set; }
    internal int? Draft => Error == null ? color.ToRgb() : null;

    public TaskbarColorEditor()
    {
        InitializeComponent();
        ColorHandle.RenderTransform = colorOffset;
        HueHandle.RenderTransform = hueOffset;
        ColorHandle.Background = Preview;
        HueHandle.Background = HueBase.Background = hueBrush;
        Unloaded += (_, _) => ReleasePointer();
    }

    internal void SelectRgb(int rgb) => Update(PickerColor.FromRgb(rgb, color.Hue));

    private void SelectChannel(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    private static bool ReadChannel(TextBox box, out byte value)
    {
        bool valid = byte.TryParse(box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && box.Text.Length <= 3 && !box.Text.Contains('\0');
        box.Tag = valid ? null : "Invalid";
        return valid;
    }

    private void OnInput(object sender, TextChangedEventArgs e)
    {
        if (updating || !IsInitialized) return;
        int rgb;
        if (sender == Hex)
        {
            if (!PickerColor.TryParseHex(Hex.Text, out rgb))
            {
                Hex.Tag = "Invalid";
                Error = "请输入 6 位十六进制值";
                DraftChanged?.Invoke();
                return;
            }
        }
        else
        {
            // Evaluate all three fields so each invalid channel is marked.
            if (!(ReadChannel(Red, out var red) & ReadChannel(Green, out var green) & ReadChannel(Blue, out var blue)))
            {
                Error = "请输入 0 到 255 的整数";
                DraftChanged?.Invoke();
                return;
            }
            rgb = (red << 16) | (green << 8) | blue;
        }
        Update(PickerColor.FromRgb(rgb, color.Hue), (TextBox)sender);
    }

    private void Update(PickerColor next, TextBox? source = null)
    {
        bool hueChanged = next.Hue != color.Hue || hueBrush.Color.A == 0;
        color = next;
        Error = null;
        int rgb = color.ToRgb();
        if (hueChanged)
        {
            int hue = new PickerColor(color.Hue, 1, 1).ToRgb();
            hueBrush.Color = TaskbarInk.FromRgb(hue);
        }
        Preview.Color = TaskbarInk.FromRgb(rgb);
        PositionHandles();
        updating = true;
        try
        {
            Hex.Tag = Red.Tag = Green.Tag = Blue.Tag = null;
            if (source != Hex) Hex.Text = $"#{rgb:X6}";
            if (source != Red) Red.Text = (rgb >> 16).ToString(CultureInfo.InvariantCulture);
            if (source != Green) Green.Text = ((rgb >> 8) & 255).ToString(CultureInfo.InvariantCulture);
            if (source != Blue) Blue.Text = (rgb & 255).ToString(CultureInfo.InvariantCulture);
        }
        finally { updating = false; }
        DraftChanged?.Invoke();
    }

    private void OnAxisSizeChanged(object sender, SizeChangedEventArgs e) => PositionHandles();

    private void PositionHandles()
    {
        colorOffset.X = color.Saturation * Spectrum.ActualWidth;
        colorOffset.Y = (1 - color.Value) * Spectrum.ActualHeight;
        hueOffset.X = color.Hue / 360 * HueBand.ActualWidth;
    }

    internal void Pick(Grid axis, Point point)
    {
        if (axis.ActualWidth <= 0 || axis.ActualHeight <= 0) return;
        double x = Math.Clamp(point.X / axis.ActualWidth, 0, 1);
        Update(axis == HueBand ? color with { Hue = 360 * x } :
            color with { Saturation = x, Value = 1 - Math.Clamp(point.Y / axis.ActualHeight, 0, 1) });
    }

    private void StartPicking(object sender, MouseButtonEventArgs e)
    {
        var axis = (Grid)sender;
        axis.Focus();
        e.Handled = true;
        PickingChanged?.Invoke(true);
        if (!axis.CaptureMouse() || !axis.IsMouseCaptured) { PickingChanged?.Invoke(false); return; }
        Pick(axis, e.GetPosition(axis));
    }

    private void OnLostCapture(object sender, MouseEventArgs e)
    {
        if (e.OriginalSource == sender) PickingChanged?.Invoke(false);
    }

    private void ContinuePicking(object sender, MouseEventArgs e)
    {
        // WPF can synchronously deliver a move while it transfers capture.
        // Only mouse-up or loss of capture ends the gesture.
        if (sender is Grid { IsMouseCaptured: true } axis && e.LeftButton == MouseButtonState.Pressed)
            Pick(axis, e.GetPosition(axis));
    }

    private void FinishPicking(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Grid { IsMouseCaptured: true } axis) return;
        Pick(axis, e.GetPosition(axis));
        axis.ReleaseMouseCapture();
        e.Handled = true;
    }

    internal void ReleasePointer()
    {
        if (Spectrum.IsMouseCaptured) Spectrum.ReleaseMouseCapture();
        if (HueBand.IsMouseCaptured) HueBand.ReleaseMouseCapture();
    }

    private void AdjustColor(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        int step = (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1) *
            (e.Key is Key.Left or Key.Down ? -1 : 1);
        Update(sender == HueBand ? color with { Hue = Math.Clamp(color.Hue + step, 0, 360) } :
            e.Key is Key.Left or Key.Right ? color with { Saturation = Math.Clamp(color.Saturation + step / 100d, 0, 1) } :
            color with { Value = Math.Clamp(color.Value + step / 100d, 0, 1) });
        e.Handled = true;
    }
}
