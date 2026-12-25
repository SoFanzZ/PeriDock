using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class DeviceDetails : System.Windows.Controls.UserControl
{
    public DeviceDetails()
    {
        InitializeComponent();
        Shortcuts.Attach(DetailsScroll, ("电量", DetailSections), ("诊断", StatusSection),
            ("驱动", DriverSection), ("提醒", ReminderSection), ("显示", DisplaySection));
        DetailsScroll.RevealOnExpansion(StatusSection, DiagnosticPanel, m => m.Details && m.InspectDevice && m.PreviewVisible);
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
            if (DataContext is not PanelViewModel { FocusDriver: true }) return;
            DriverEditor.Focus();
            DetailsScroll.ScrollToVerticalOffset(DriverSection.TranslatePoint(default, DetailSections).Y);
        };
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
        var target = editor == DriverEditor ? DriverSection : ReminderSection;
        editor.Focus();
        editor.SelectAll();
        DetailsScroll.ScrollToVerticalOffset(target.TranslatePoint(default, DetailSections).Y);
    }
}
