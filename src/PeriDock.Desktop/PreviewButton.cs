using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

// A refresh can rebind a still-pressed button before WPF issues its Click on release.
// Never let a press on "stop" become an activation of the new "start" button.
public sealed class PreviewButton : GuardedButton { }

public sealed class DriverButton : GuardedButton
{
    private DeviceCard? CurrentCard => (DataContext as DeviceRow)?.Card ??
        (DataContext as PanelViewModel ?? Window.GetWindow(this)?.DataContext as PanelViewModel)?.Selected?.Card;

    protected override object? Capture() => (CommandParameter, CurrentCard);
    protected override bool Matches(object initial) =>
        initial is ValueTuple<object?, DeviceCard?> value && Equals(value.Item1, CommandParameter) &&
        value.Item2 is { } original && CurrentCard is { } current && DriverLauncher.SameCommand(original, current);
}

public abstract class GuardedButton : Button
{
    private object? pressed;
    protected virtual object? Capture() => CommandParameter;
    protected virtual bool Matches(object initial) => initial.Equals(CommandParameter);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        pressed = Capture();
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        pressed = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.IsRepeat && e.Key is Key.Space or Key.Enter) pressed = Capture();
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key is Key.Space or Key.Enter) pressed = null;
    }

    protected override void OnClick()
    {
        if (pressed == null || Matches(pressed)) base.OnClick();
        // Slot buttons inherit the individual receiver choice, not the panel.
        else if ((DataContext as PanelViewModel ?? Window.GetWindow(this)?.DataContext as PanelViewModel) is { } model)
            model.Message("设备连接已变化，请重新确认。");
    }
}
