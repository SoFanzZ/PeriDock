using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class MainWindow
{
    private ContextMenu? openMenu;

    private void OnDeviceMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (dragging || sender is not FrameworkElement { DataContext: DeviceRow row, ContextMenu: { } menu } ||
            !PrepareActions(menu, row))
        {
            e.Handled = true;
            return;
        }
    }

    private void OnDeviceMenuOpened(object sender, RoutedEventArgs e) => openMenu = (ContextMenu)sender;

    // One popup for the window. Build its contents only in response to the native WPF
    // context-menu gesture (right click, menu key or Shift+F10).
    internal bool PrepareActions(ContextMenu menu, DeviceRow row)
    {
        menu.Items.Clear();
        var actions = viewModel.ActionsFor(row);
        if (actions.Count == 0) return false;
        menu.Resources.MergedDictionaries.Clear();
        menu.Resources.MergedDictionaries.Add(viewModel.DisplayTheme.CreateResources());
        AutomationProperties.SetName(menu, row.Title + "的操作");
        foreach (var action in actions)
        {
            if (action.Divider)
            {
                var separator = new Separator { Height = 1, Margin = new Thickness(9, 4, 9, 4) };
                separator.SetResourceReference(BackgroundProperty, "Rule");
                menu.Items.Add(separator);
            }
            var item = new MenuItem
            {
                Header = action.Label, Tag = action.Icon, InputGestureText = action.Shortcut,
                IsEnabled = action.Enabled, Style = (Style)FindResource("DeviceMenuItemStyle")
            };
            item.Click += (_, _) =>
            {
                if (!viewModel.TryAction(row, action) && viewModel.Home)
                    viewModel.Message("设备状态已变化，请重新选择操作。");
            };
            menu.Items.Add(item);
        }
        return true;
    }

    private void OnDeviceMenuClosed(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || openMenu != menu) return;
        openMenu = null;
        // MenuItem.Click runs after the popup closes. Preserve the click target until
        // input has been dispatched, then drop all references to that device.
        Dispatcher.InvokeAsync(() =>
        {
            if (menu.IsOpen || openMenu != null) return;
            menu.Items.Clear();
            menu.ClearValue(AutomationProperties.NameProperty);
            if (IsVisible && !IsActive && viewModel.Home && viewModel.Renaming == null && !AllowClose) Dismiss();
        }, DispatcherPriority.ContextIdle);
    }
}
