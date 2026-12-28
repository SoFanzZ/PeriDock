using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class DeviceDetails : System.Windows.Controls.UserControl
{
    private void OnCompareHistory(object sender, RoutedEventArgs e) =>
        (DataContext as PanelViewModel)?.ToggleTimeline();

    public DeviceDetails()
    {
        InitializeComponent();
        Shortcuts.Attach(DetailsScroll, ("电量", DetailSections), ("诊断", StatusSection),
            ("驱动", DriverSection), ("提醒", ReminderSection), ("显示", DisplaySection));
        DetailsScroll.RevealOnExpansion(StatusSection, DiagnosticPanel, m => m.Details && m.InspectDevice && m.PreviewVisible);
        // When the pending-edits bar appears, don't cover the field being edited.
        DetailsScroll.ScrollChanged += (_, change) =>
        {
            if (change.OriginalSource != DetailsScroll || change.ViewportHeightChange >= 0 ||
                !DraftActions.IsVisible || !DetailsScroll.IsKeyboardFocusWithin ||
                System.Windows.Input.Keyboard.FocusedElement is not FrameworkElement field ||
                !DetailSections.IsAncestorOf(field)) return;
            double bottom = field.TranslatePoint(new Point(0, field.ActualHeight), DetailSections).Y;
            if (bottom > change.VerticalOffset + change.ViewportHeight)
                DetailsScroll.ScrollToVerticalOffset(bottom + 6 - change.ViewportHeight);
        };
        ((FrameworkElement)Shortcuts.Children[0]).SetBinding(VisibilityProperty, new Binding(nameof(PanelViewModel.ShowOverview))
        {
            Converter = new System.Windows.Controls.BooleanToVisibilityConverter()
        });
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is PanelViewModel old)
                PropertyChangedEventManager.RemoveHandler(old, FocusRejected, nameof(PanelViewModel.RejectedField));
            if (e.NewValue is PanelViewModel model)
                PropertyChangedEventManager.AddHandler(model, FocusRejected, nameof(PanelViewModel.RejectedField));
        };
        Loaded += (_, _) =>
        {
            if (DataContext is PanelViewModel { FocusConnections: true })
            {
                if (MergeTarget.SelectedItem != null) ShowBindingReview();
                else ShowBindingSection();
                return;
            }
            if (DataContext is not PanelViewModel { FocusDriver: true }) return;
            DriverEditor.Focus();
            DetailsScroll.ScrollToVerticalOffset(DriverSection.TranslatePoint(default, DetailSections).Y);
        };
    }

    private void OnBindingShortcut(object sender, RoutedEventArgs args) => ShowBindingSection();

    private void OnUseSuggestion(object sender, RoutedEventArgs args)
    {
        if (DataContext is not PanelViewModel model || !model.SelectSuggestedConnection()) return;
        ShowBindingReview();
    }

    private void ShowBindingReview()
    {
        MergeTarget.Focus();
        DetailsScroll.ScrollToEnd();
    }

    private object? initialSelection;
    private void OnConnectionListOpened(object? sender, EventArgs args) => initialSelection = MergeTarget.SelectedValue;

    private void OnConnectionChosen(object? sender, EventArgs args)
    {
        // Only reveal the new choices after the user closes the list, never on inventory refresh.
        if (MergeTarget.IsVisible && MergeTarget.SelectedItem != null && !Equals(initialSelection, MergeTarget.SelectedValue))
            DetailsScroll.ScrollToEnd();
        initialSelection = null;
    }

    private void ShowBindingSection()
    {
        DetailsScroll.ScrollToVerticalOffset(BindingSection.TranslatePoint(default, DetailSections).Y);
        if (UseSuggestion.IsVisible) UseSuggestion.Focus();
        else if (MergeTarget.IsVisible && MergeTarget.IsEnabled) MergeTarget.Focus();
        else if (SplitButton.IsVisible) BindingSection.Focus();
        else if (ShowOnTaskbar.IsEnabled) ShowOnTaskbar.Focus();
        else IconPicker.Focus();
    }

    private void FocusRejected(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not PanelViewModel model || model != DataContext || e.PropertyName != nameof(PanelViewModel.RejectedField)) return;
        var editor = model.RejectedField switch
        {
            nameof(model.DriverUrl) => DriverEditor,
            nameof(model.Order) => OrderEditor,
            nameof(model.Low) => LowEditor,
            nameof(model.Critical) => CriticalEditor,
            _ => AliasEditor
        };
        var target = editor == DriverEditor ? DriverSection :
            editor == AliasEditor || editor == OrderEditor ? DisplaySection : ReminderSection;
        editor.Focus();
        editor.SelectAll();
        // The notice above the page can shrink the viewport. On a small screen the
        // section heading alone may consume the space needed for the rejected input.
        var rejected = model.RejectedField;
        Dispatcher.InvokeAsync(() =>
        {
            if (DataContext != model || model.RejectedField != rejected || !model.Details) return;
            double top = target.TranslatePoint(default, DetailSections).Y;
            double bottom = editor.TranslatePoint(new Point(0, editor.ActualHeight), DetailSections).Y;
            DetailsScroll.ScrollToVerticalOffset(Math.Max(top, bottom + 6 - DetailsScroll.ViewportHeight));
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }
}
