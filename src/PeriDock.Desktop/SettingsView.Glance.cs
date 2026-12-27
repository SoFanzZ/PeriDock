using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class SettingsView
{
    private GlanceShortcut candidate;

    private void OnGlanceCustom(object sender, RoutedEventArgs e)
    {
        GlanceOptions.Visibility = Visibility.Collapsed;
        GlanceRecording.Visibility = Visibility.Visible;
        DisplayCandidate(default, "按住 Ctrl 或 Alt，再按字母、数字或 F1–F11。");
        GlanceRecorder.Focus();
    }

    private void DisplayCandidate(GlanceShortcut key, string hint)
    {
        candidate = key;
        GlanceConfirm.IsEnabled = key != GlanceShortcut.Disabled;
        GlanceCandidate.Text = GlanceConfirm.IsEnabled ? key.Label : "请按组合键";
        GlancePrompt.Text = hint;
    }

    private void EndRecording(bool restoreFocus)
    {
        if (GlanceRecording.Visibility != Visibility.Visible) return;
        GlanceRecording.Visibility = Visibility.Collapsed;
        GlanceOptions.Visibility = Visibility.Visible;
        if (restoreFocus) GlanceCustom.Focus();
    }

    private void OnRecordingFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!GlanceRecording.IsKeyboardFocusWithin) EndRecording(false);
    }

    private void OnCancelGlance(object sender, RoutedEventArgs e) => EndRecording(true);

    private void OnConfirmGlance(object sender, RoutedEventArgs e) => ConfirmGlance();

    private void ConfirmGlance()
    {
        if (!GlanceConfirm.IsEnabled || DataContext is not PanelViewModel model) return;
        EndRecording(true);
        model.SelectedGlanceKey = candidate;
    }

    private void OnRecordingKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = RecordGlanceKey(Keyboard.Modifiers, key, e.IsRepeat, e.OriginalSource == GlanceRecorder);
    }

    // Capture only inside this editor. The existing global shortcut stays registered
    // until Windows accepts its replacement. Never record a sequence of keystrokes.
    internal bool RecordGlanceKey(ModifierKeys modifiers, Key key, bool repeat, bool inRecorder)
    {
        if (GlanceRecording.Visibility != Visibility.Visible) return false;
        if (key == Key.Escape)
        {
            EndRecording(true);
            return true;
        }
        if (!inRecorder || key == Key.Tab) return false;
        if (repeat || key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift)
            return true;
        if (key == Key.Enter && modifiers == ModifierKeys.None)
        {
            ConfirmGlance();
            return true;
        }

        // WPF Alt/Control/Shift share the MOD_ALT / MOD_CONTROL / MOD_SHIFT bits.
        var next = new GlanceShortcut((uint)modifiers, (uint)KeyInterop.VirtualKeyFromKey(key));
        if (next.IsValid && next != GlanceShortcut.Disabled)
            DisplayCandidate(next, "确定后全局生效，按 Esc 取消。");
        else
            DisplayCandidate(default, "组合不可用，请试试 Ctrl + Alt + 字母。");
        return true;
    }

    private void OnStepGlance(object sender, RoutedEventArgs e)
    {
        if (DataContext is PanelViewModel model)
            model.SetGlanceSeconds(model.GlanceSeconds + (sender == GlanceLonger ? 1 : -1));
    }

    private void OnGlanceTimeFocus(object sender, KeyboardFocusChangedEventArgs e) => GlanceTime.SelectAll();
    private void OnGlanceTimeCommit(object sender, KeyboardFocusChangedEventArgs e) => CommitGlanceTime();

    internal void CommitGlanceTime()
    {
        if (DataContext is not PanelViewModel model) return;
        if (int.TryParse(GlanceTime.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds)
            && GlanceDuration.IsValid(seconds))
            model.SetGlanceSeconds(seconds);
        else
            model.Message("显示时长请输入 1–60 秒的整数，已保留原时长。");
        GlanceTime.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
    }

    private void OnGlanceTimeKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Enter:
                CommitGlanceTime();
                break;
            case Key.Escape:
                GlanceTime.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
                GlanceCustom.Focus();
                break;
            case Key.Up:
            case Key.Down:
                CommitGlanceTime();
                OnStepGlance(e.Key == Key.Up ? GlanceLonger : GlanceShorter, e);
                break;
            default: return;
        }
        GlanceTime.SelectAll();
        e.Handled = true;
    }
}
