using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Desktop;

public partial class MainWindow
{
    internal sealed record Grab(Button Card, DeviceRow Row, ItemsControl List, Point Start)
    {
        public bool Moved(Point current) =>
            Math.Abs(current.X - Start.X) >= SystemParameters.MinimumHorizontalDragDistance ||
            Math.Abs(current.Y - Start.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }
    private readonly DispatcherTimer edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private Grab? grab;
    private bool dragging;
    private int scrollDirection;

    private void InitializeReorder()
    {
        DeviceScroll.PreviewMouseLeftButtonDown += PrepareDrag;
        DeviceScroll.PreviewMouseMove += MoveDrag;
        DeviceScroll.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (grab == null) return;
            if (!dragging) { grab = null; return; }
            e.Handled = true;
            var target = FindDrop(e.GetPosition(DeviceScroll), out bool after);
            EndDrag(target, after);
        };
        DeviceScroll.LostMouseCapture += (_, e) =>
        {
            if (e.OriginalSource == DeviceScroll) EndDrag();
        };
        DeviceScroll.IsVisibleChanged += (_, _) => { if (!DeviceScroll.IsVisible) EndDrag(); };
        Deactivated += (_, _) => EndDrag();
        Closed += (_, _) => EndDrag();
        PreviewKeyDown += (_, e) =>
        {
            if (!dragging) return;
            e.Handled = true;
            if (e.Key == Key.Escape) EndDrag();
        };
        edgeScroll.Tick += (_, _) =>
        {
            if (!dragging || Mouse.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
            DeviceScroll.ScrollToVerticalOffset(DeviceScroll.VerticalOffset + 12 * scrollDirection);
            DeviceScroll.UpdateLayout();
            if (dragging) ShowDrop(Mouse.GetPosition(DeviceScroll));
        };
    }

    private static T? ParentOfType<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element != null)
        {
            if (element is T match) return match;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return null;
    }

    private void PrepareDrag(object sender, MouseButtonEventArgs e)
    {
        EndDrag();
        grab = GrabCard(e.OriginalSource as DependencyObject, e.GetPosition(DeviceScroll));
    }

    internal Grab? GrabCard(DependencyObject? source, Point start)
    {
        // Keep the initial capture with the Button. Ordinary clicks, including the nested
        // rename button and the separate driver link, must still use normal WPF commands.
        if (!viewModel.Home || !viewModel.Grouped || viewModel.Renaming != null ||
            ParentOfType<Button>(source) is not { DataContext: DeviceRow row } card ||
            card.Command != viewModel.SelectDevice || ParentOfType<ItemsControl>(card) is not { } list) return null;
        return new(card, row, list, start);
    }

    private void MoveDrag(object sender, MouseEventArgs e)
    {
        if (grab is not { } item) return;
        if (e.LeftButton != MouseButtonState.Pressed || !item.Card.IsVisible) { EndDrag(); return; }
        var position = e.GetPosition(DeviceScroll);
        if (!dragging)
        {
            if (!item.Moved(position)) return;
            if (!item.Card.IsMouseCaptured || !viewModel.BeginReorder(item.Row)) { grab = null; return; }
            dragging = true;
            if (!DeviceScroll.CaptureMouse()) { EndDrag(); return; }
            item.Card.Opacity = 0.55;
        }
        e.Handled = true;
        ShowDrop(position);
    }

    private static bool Inside(ScrollViewer viewport, Point p) => p.X >= 0 && p.X < viewport.ActualWidth &&
        p.Y >= 0 && p.Y < viewport.ActualHeight;

    private void ShowDrop(Point position)
    {
        var target = FindDrop(position, out _);
        DeviceScroll.Cursor = target != null ? Cursors.SizeNS : Cursors.No;
        DropIndicator.Visibility = target != null ? Visibility.Visible : Visibility.Collapsed;
        scrollDirection = !Inside(DeviceScroll, position) ? 0 : position.Y < 24 && DeviceScroll.VerticalOffset > 0 ? -1 :
            position.Y >= DeviceScroll.ActualHeight - 24 && DeviceScroll.VerticalOffset < DeviceScroll.ScrollableHeight ? 1 : 0;
        if (scrollDirection == 0) edgeScroll.Stop();
        else edgeScroll.Start();
    }

    private DeviceRow? FindDrop(Point position, out bool after)
    {
        after = false;
        if (grab is not { } item || !item.List.IsVisible || !item.Card.IsVisible) return null;
        var target = DropAt(DeviceScroll, item.List, position, out after, out var marker);
        if (target == null) return null;
        DropIndicator.Width = marker.Width;
        DropIndicator.RenderTransform = new TranslateTransform(marker.X, marker.Y);
        return target;
    }

    internal static DeviceRow? DropAt(ScrollViewer viewport, ItemsControl list, Point position,
        out bool after, out Rect marker)
    {
        after = false;
        marker = Rect.Empty;
        if (!Inside(viewport, position)) return null;
        // Hit-test only the source section, including the small gaps between its cards.
        var local = viewport.TranslatePoint(position, list);
        if (local.X < 0 || local.X >= list.ActualWidth || local.Y < 0 || local.Y >= list.ActualHeight) return null;
        for (int index = 0; index < list.Items.Count; index++)
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container) continue;
            var start = container.TranslatePoint(new Point(), viewport);
            double top = start.Y - container.Margin.Top, bottom = start.Y + container.ActualHeight + container.Margin.Bottom;
            if (position.Y < top || position.Y >= bottom) continue;
            after = position.Y >= start.Y + container.ActualHeight / 2;
            double line = after ? bottom - container.Margin.Bottom / 2 : top - container.Margin.Bottom / 2;
            marker = new Rect(start.X, Math.Clamp(line - 1.5, 0, Math.Max(0, viewport.ActualHeight - 3)),
                container.ActualWidth, 3);
            return list.Items[index] as DeviceRow;
        }
        return null;
    }

    private void EndDrag(DeviceRow? target = null, bool after = false)
    {
        var item = grab;
        grab = null;
        if (!dragging) return;
        dragging = false;
        edgeScroll.Stop();
        DropIndicator.Visibility = Visibility.Collapsed;
        DeviceScroll.ClearValue(CursorProperty);
        item?.Card.ClearValue(OpacityProperty);
        if (DeviceScroll.IsMouseCaptured) DeviceScroll.ReleaseMouseCapture();
        viewModel.FinishReorder(target, after);
    }
}
