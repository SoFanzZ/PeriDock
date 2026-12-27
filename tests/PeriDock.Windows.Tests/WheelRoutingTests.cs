using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace PeriDock.Windows.Tests;

public sealed partial class DesktopTests
{
    private static ScrollViewer WheelPage(params UIElement[] controls)
    {
        var content = new StackPanel();
        foreach (var control in controls) content.Children.Add(control);
        content.Children.Add(new Border { Height = 1200 });
        return new ScrollViewer
        {
            Style = (Style)System.Windows.Application.Current.FindResource("PageScroll"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = content
        };
    }

    // Reproduce WPF's paired input events on the test controls without sending OS input.
    private static void Wheel(UIElement source, int delta)
    {
        var e = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent
        };
        source.RaiseEvent(e);
        if (e.Handled) return;
        e.RoutedEvent = UIElement.MouseWheelEvent;
        source.RaiseEvent(e);
    }

    private static void CheckWheelRouting()
    {
        var picker = new ComboBox { ItemsSource = new[] { "USB", "蓝牙", "2.4G" }, SelectedIndex = 1 };
        var line = new TextBox { Text = "键盘" };
        var position = new Slider
        {
            Style = (Style)System.Windows.Application.Current.FindResource("PositionSlider"), Value = 4
        };
        var report = new TextBox
        {
            Height = 90, IsReadOnly = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = string.Join(Environment.NewLine, Enumerable.Range(1, 80))
        };
        var page = WheelPage(picker, line, position, report);
        void Layout()
        {
            var size = new Size(360, 300);
            page.Measure(size);
            page.Arrange(new Rect(size));
            page.UpdateLayout();
        }
        Layout();
        var button = Assert.Single(Descendants<ToggleButton>(picker));
        var editor = Assert.Single(Descendants<ScrollViewer>(line));
        var inner = Assert.Single(Descendants<ScrollViewer>(report));
        Assert.True(inner.ScrollableHeight > 0);
        // Even a focused selector's default handler must never see this wheel event.
        bool reachedPicker = false;
        picker.AddHandler(UIElement.MouseWheelEvent, new MouseWheelEventHandler((_, _) => reachedPicker = true), true);
        Wheel(picker, 120);
        Layout();
        foreach (var control in new UIElement[] { button, picker, editor, Assert.Single(Descendants<Thumb>(position)) })
        {
            Wheel(control, -120);
            Layout();
            Assert.True(page.VerticalOffset > 0);
            Wheel(control, 120);
            Layout();
            Assert.Equal(0, page.VerticalOffset);
        }
        Assert.False(reachedPicker);
        Assert.Equal(1, picker.SelectedIndex);
        Assert.Equal(4, position.Value);

        Wheel(inner, -120);
        Layout();
        Assert.True(inner.VerticalOffset > 0);
        Assert.Equal(0, page.VerticalOffset);
        inner.ScrollToBottom();
        Layout();
        Wheel(inner, -120);
        Layout();
        Assert.True(page.VerticalOffset > 0);
        inner.ScrollToTop();
        Layout();
        Wheel(inner, 120);
        Layout();
        Assert.Equal(0, page.VerticalOffset);
    }

    private static void CheckOpenPickerWheel()
    {
        static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var picker = new ComboBox { ItemsSource = Enumerable.Range(1, 50), SelectedIndex = 0, MaxDropDownHeight = 96 };
        var page = WheelPage(picker);
        var window = new Window
        {
            Content = page, Width = 360, Height = 300, ShowInTaskbar = false,
            ShowActivated = false, Opacity = 0, Left = -20000, Top = -20000
        };
        try
        {
            window.Show();
            Flush();
            var popup = Assert.IsType<Popup>(picker.Template.FindName("PART_Popup", picker));
            popup.Child.Opacity = 0;
            picker.IsDropDownOpen = true;
            Flush();
            var list = Assert.Single(Descendants<ScrollViewer>(popup.Child));
            Assert.True(list.ScrollableHeight > 0);
            Wheel(Descendants<ComboBoxItem>(list).First(), -120);
            Flush();
            Assert.True(list.VerticalOffset > 0);
            list.ScrollToTop();
            Flush();
            Wheel(picker, -120);
            Flush();
            Assert.True(list.VerticalOffset > 0);
            list.ScrollToBottom();
            Flush();
            Wheel(Descendants<ComboBoxItem>(list).Last(), -120);
            Flush();
            Assert.Equal(0, page.VerticalOffset);
            Assert.True(picker.IsDropDownOpen);
            picker.IsDropDownOpen = false;
            Flush();
            Wheel(picker, -120);
            Flush();
            Assert.True(page.VerticalOffset > 0);
            Assert.Equal(0, picker.SelectedIndex);
        }
        finally { window.Close(); }
    }
}
