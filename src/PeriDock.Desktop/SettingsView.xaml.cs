using System.ComponentModel;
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
        SettingsScroll.RevealOnExpansion(TaskbarRow, PlacementEditor, m => m.SettingsOpen && m.TaskbarEditor.Editing,
            preferActions: true);
        SettingsScroll.RevealOnExpansion(BackupSection, LocalPanel, m => m.SettingsOpen && m.ShowLocalPreview);
        SettingsScroll.RevealOnExpansion(BackupSection, RestorePanel, m => m.SettingsOpen && m.ShowRestorePreview);
        SettingsScroll.RevealOnExpansion(BackupSection, OldPanel, m => m.SettingsOpen && m.ShowOldConnections);
        SettingsScroll.RevealOnExpansion(DiagnosticSection, DiagnosticPanel, m => m.SettingsOpen && m.PreviewVisible);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PanelViewModel old)
            {
                PropertyChangedEventManager.RemoveHandler(old, OnTaskbarRequested, nameof(PanelViewModel.FocusTaskbar));
                PropertyChangedEventManager.RemoveHandler(old, OnDiagnosticsRequested, nameof(PanelViewModel.FocusDiagnostics));
                PropertyChangedEventManager.RemoveHandler(old, OnPointRequested, nameof(PanelViewModel.ShowLocalPreview));
                PropertyChangedEventManager.RemoveHandler(old, OnPointRequested, nameof(PanelViewModel.ShowRestorePreview));
            }
            if (e.NewValue is PanelViewModel model)
            {
                PropertyChangedEventManager.AddHandler(model, OnTaskbarRequested, nameof(PanelViewModel.FocusTaskbar));
                PropertyChangedEventManager.AddHandler(model, OnDiagnosticsRequested, nameof(PanelViewModel.FocusDiagnostics));
                PropertyChangedEventManager.AddHandler(model, OnPointRequested, nameof(PanelViewModel.ShowLocalPreview));
                PropertyChangedEventManager.AddHandler(model, OnPointRequested, nameof(PanelViewModel.ShowRestorePreview));
            }
            DisplayPoint(e.NewValue as PanelViewModel);
        };
    }

    private void OnPointRequested(object? sender, PropertyChangedEventArgs e)
    {
        if (sender == DataContext) DisplayPoint(sender as PanelViewModel);
    }

    private void DisplayPoint(PanelViewModel? model)
    {
        // Publish the complete review before the first layout / scroll pass.
        LocalText.Text = model?.LocalSummary ?? "";
        LocalPanel.Visibility = model?.ShowLocalPreview == true ? Visibility.Visible : Visibility.Collapsed;
        RestoreText.Text = model?.RestoreSummary ?? "";
        RestorePanel.Visibility = model?.ShowRestorePreview == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != SettingsScroll || e.ExtentHeight <= 0) return;
        // Keep Save and Cancel alongside the position slider on short work areas.
        if (e.ViewportHeightChange != 0)
            PlacementHint.Visibility = e.ViewportHeight < 216 ? Visibility.Collapsed : Visibility.Visible;
        // Only offer a shortcut while the bottom card is out of view.
        UpdateShortcut.Visibility = SettingsScroll.ScrollableHeight - e.VerticalOffset >= UpdateSection.ActualHeight
            ? Visibility.Visible : Visibility.Collapsed;
        if (!initialLayout) return;
        initialLayout = false;
        if (DataContext is PanelViewModel { FocusTaskbar: true }) ShowTaskbar();
        else if (DataContext is PanelViewModel { FocusDiagnostics: true }) ShowDiagnostics();
        else if (DataContext is PanelViewModel { FocusUpdates: true }) ShowUpdates();
    }

    private void OnDiagnosticsRequested(object? sender, PropertyChangedEventArgs e)
    {
        if (!initialLayout && sender == DataContext) ShowDiagnostics();
    }

    private void ShowDiagnostics()
    {
        if (DataContext is not PanelViewModel { SettingsOpen: true, FocusDiagnostics: true } model) return;
        model.DiagnosticsRevealed();
        if (IsVisible && Window.GetWindow(this)?.IsActive == true) DiagnosticPreviewButton.Focus();
        SettingsScroll.ScrollToVerticalOffset(Math.Max(0, DiagnosticSection.TranslatePoint(default, SettingsSections).Y - 6));
    }

    private void OnUpdateLink(object sender, RoutedEventArgs e) => ShowUpdates();

    private void OnTaskbarRequested(object? sender, PropertyChangedEventArgs e)
    {
        if (!initialLayout && sender == DataContext && e.PropertyName == nameof(PanelViewModel.FocusTaskbar))
            ShowTaskbar();
    }

    private void ShowTaskbar()
    {
        if (DataContext is not PanelViewModel { SettingsOpen: true, FocusTaskbar: true } model) return;
        model.TaskbarRevealed();
        if (IsVisible && Window.GetWindow(this)?.IsActive == true) TaskbarPicker.Focus();
        ExpandTaskbar(true);
    }

    private void OnTaskbarPicker(object sender, RoutedEventArgs e) =>
        ExpandTaskbar(TaskbarOptions.Visibility != Visibility.Visible);

    private void ExpandTaskbar(bool expand)
    {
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
