using System.Windows;
using System.Windows.Controls;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    private bool initialLayout = true;

    public SettingsView()
    {
        InitializeComponent();
        SettingsScroll.ScrollChanged += OnScrollChanged;
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != SettingsScroll || e.ExtentHeight <= 0) return;
        // Only offer a shortcut while the bottom card is out of view.
        UpdateShortcut.Visibility = SettingsScroll.ScrollableHeight - e.VerticalOffset >= UpdateSection.ActualHeight
            ? Visibility.Visible : Visibility.Collapsed;
        if (!initialLayout) return;
        initialLayout = false;
        if (DataContext is PanelViewModel { FocusUpdates: true }) ShowUpdates();
    }

    private void OnUpdateLink(object sender, RoutedEventArgs e) => ShowUpdates();

    private void OnTaskbarPicker(object sender, RoutedEventArgs e)
    {
        bool expand = TaskbarOptions.Visibility != Visibility.Visible;
        if (!expand && DataContext is PanelViewModel model) model.TaskbarEditor.Finish(false);
        TaskbarOptions.Visibility = expand ? Visibility.Visible : Visibility.Collapsed;
        TaskbarArrow.RenderTransform = new System.Windows.Media.RotateTransform(expand ? 180 : 0);
    }

    private void ShowUpdates()
    {
        if (IsVisible) UpdateSection.Focus();
        SettingsScroll.ScrollToEnd();
    }
}
