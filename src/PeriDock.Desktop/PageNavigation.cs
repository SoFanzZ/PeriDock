using System.Windows;
using System.Windows.Controls;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

internal static class PageNavigation
{
    // An inline preview can appear entirely below its button. Reveal it once after
    // layout, without moving focus onto a confirmation button or pinning the scroll.
    internal static void RevealOnExpansion(this ScrollViewer viewer, FrameworkElement section, FrameworkElement panel,
        Func<PanelViewModel, bool> requested, bool preferActions = false)
    {
        bool expanded = false;
        viewer.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource != viewer || e.ViewportHeight <= 0) return;
            // Detached templates can briefly show the unbound default Visibility. Only
            // an actual preview request on the current page may cause a scroll.
            var visible = viewer.DataContext is PanelViewModel model && requested(model) &&
                panel.Visibility == Visibility.Visible && panel.ActualHeight > 0;
            if (expanded == visible) return;
            expanded = visible;
            if (!visible) return;

            var content = (FrameworkElement)viewer.Content;
            double top = panel.TranslatePoint(default, content).Y;
            double bottom = top + panel.ActualHeight;
            if (top >= e.VerticalOffset && bottom <= e.VerticalOffset + e.ViewportHeight) return;

            double heading = section.TranslatePoint(default, content).Y;
            double offset = Math.Max(heading - 6, bottom + 14 - e.ViewportHeight);
            if (preferActions && panel.ActualHeight + 12 > e.ViewportHeight)
            {
                viewer.ScrollToVerticalOffset(Math.Max(0, bottom + 6 - e.ViewportHeight));
                return;
            }
            viewer.ScrollToVerticalOffset(Math.Max(0, Math.Min(top - 6, offset)));
        };
    }
}
