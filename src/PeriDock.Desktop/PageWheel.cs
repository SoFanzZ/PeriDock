using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PeriDock.Desktop;

/// <summary>Keep wheel input on the nearest scrollable surface without editing values.</summary>
public static class PageWheel
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PageWheel), new PropertyMetadata(false, OnEnabledChanged));

    public static bool GetEnabled(ScrollViewer viewer) => (bool)viewer.GetValue(EnabledProperty);
    public static void SetEnabled(ScrollViewer viewer, bool value) => viewer.SetValue(EnabledProperty, value);

    private static void OnEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not ScrollViewer page) return;
        if ((bool)e.NewValue) page.PreviewMouseWheel += Route;
        else page.PreviewMouseWheel -= Route;
    }

    private static void Route(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;
        var page = (ScrollViewer)sender;
        bool redirect = false;
        for (var node = e.OriginalSource as DependencyObject; node != null;
             node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            // With the list open, capture can send the wheel to the picker button.
            // A wheel inside the popup already reaches its own ScrollViewer directly.
            if (node is ComboBox { IsDropDownOpen: true } picker)
            {
                e.Handled = true;
                if (picker.Template.FindName("DropDownScroll", picker) is ScrollViewer list)
                    Forward(list, e);
                return;
            }
            if (node is ScrollViewer viewer && (viewer == page || CanScroll(viewer, e.Delta)))
            {
                if (redirect) Forward(viewer, e);
                return;
            }
            // A focused picker changes selection and even a single-line editor has
            // a ScrollViewer that consumes wheel events when it cannot scroll.
            if (node is ComboBox or Slider or TextBox or ScrollViewer) redirect = true;
        }
    }

    private static bool CanScroll(ScrollViewer viewer, int delta) =>
        viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled &&
        (delta > 0 ? viewer.VerticalOffset > 0 : viewer.VerticalOffset < viewer.ScrollableHeight);

    private static void Forward(ScrollViewer target, MouseWheelEventArgs e)
    {
        // Raise just the bubbling half so WPF retains its wheel and item scrolling rules.
        e.Handled = true;
        target.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent
        });
    }
}
