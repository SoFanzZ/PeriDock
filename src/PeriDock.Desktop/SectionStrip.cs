using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace PeriDock.Desktop;

/// <summary>In-page shortcuts. Scrolling changes the highlight without stealing keyboard focus.</summary>
public sealed class SectionStrip : UniformGrid
{
    internal void Attach(ScrollViewer viewer, params (string Label, FrameworkElement Start)[] sections)
    {
        var content = (FrameworkElement)viewer.Content;
        var tabs = new RadioButton[sections.Length];
        bool scrolling = true;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.Contained);
        for (int i = 0; i < sections.Length; i++)
        {
            var (label, section) = sections[i];
            var tab = new RadioButton { Content = label };
            tab.SetResourceReference(StyleProperty, "SectionTab");
            // Automation selects a radio button without always sending a Click.
            tab.Checked += (_, _) => { if (!scrolling) viewer.ScrollToVerticalOffset(Offset(section)); };
            tab.Click += (_, _) =>
            {
                if (viewer.VerticalOffset != Offset(section)) viewer.ScrollToVerticalOffset(Offset(section));
            };
            tab.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Left or Key.Right) || Keyboard.Modifiers != ModifierKeys.None) return;
                int direction = e.Key == Key.Left ? -1 : 1;
                int next = Array.IndexOf(tabs, tab) + direction;
                if (next >= 0 && next < tabs.Length && tabs[next].Visibility == Visibility.Visible)
                {
                    tabs[next].Focus();
                    tabs[next].IsChecked = true;
                }
                e.Handled = true;
            };
            Children.Add(tab);
            tabs[i] = tab;
        }

        viewer.ScrollChanged += (_, e) =>
        {
            if (e.OriginalSource != viewer || e.ExtentHeight <= 0) return;
            // A heading inside the top padding already belongs to the visible card.
            // Keep the first shortcut at the very top unless it is hidden (e.g. offline).
            double lead = e.VerticalOffset <= 1 ? 1 : Math.Clamp(e.ViewportHeight * 0.12, 1, 44);
            int active = 0;
            if (viewer.ScrollableHeight > 0 && viewer.ScrollableHeight - e.VerticalOffset <= 1)
                active = sections.Length - 1;
            else
                for (int i = 1; i < sections.Length; i++)
                    if (tabs[i].Visibility == Visibility.Visible && Offset(sections[i].Start) <= e.VerticalOffset + lead) active = i;
            scrolling = true;
            try { tabs[active].IsChecked = true; }
            finally { scrolling = false; }
        };
        tabs[0].IsChecked = true;
        scrolling = false;

        double Offset(FrameworkElement marker) => Math.Max(0, marker.TranslatePoint(default, content).Y);
    }
}
