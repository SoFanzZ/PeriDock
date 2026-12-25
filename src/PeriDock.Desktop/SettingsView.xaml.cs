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
        Shortcuts.Attach(SettingsScroll, ("常用", SettingsSections), ("设备与历史", DevicesSection),
            ("备份维护", BackupSection), ("版本更新", UpdateSection));
        SettingsScroll.ScrollChanged += OnScrollChanged;
        SettingsScroll.RevealOnExpansion(BackupSection, RestorePanel, m => m.SettingsOpen && m.ShowRestorePreview);
        SettingsScroll.RevealOnExpansion(DiagnosticSection, DiagnosticPanel, m => m.SettingsOpen && m.PreviewVisible);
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
        // Keep the control available when the device list expands on a short work area.
        if (expand) SettingsScroll.ScrollToVerticalOffset(Math.Max(0, TaskbarRow.TranslatePoint(default, SettingsSections).Y - 6));
        else SettingsScroll.ScrollToTop();
    }

    private void ShowUpdates()
    {
        if (IsVisible) UpdateSection.Focus();
        SettingsScroll.ScrollToEnd();
    }
}
