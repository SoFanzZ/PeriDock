using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.Shell;

// Owns the non-activating detail window and the lifetime of the shell notification.
internal sealed class TaskbarPointer : IDisposable
{
    private static readonly TimeSpan NormalInterval = TimeSpan.FromMilliseconds(190);
    private static readonly TimeSpan HoverInterval = TimeSpan.FromMilliseconds(75);
    private static readonly TimeSpan ActivationInterval = TimeSpan.FromMilliseconds(12);
    private readonly DispatcherTimer timer = new(DispatcherPriority.Input) { Interval = NormalInterval };
    private long settlingUntil;
    private DispatcherOperation? restorePending;
    private IDisposable? activation;
    private TaskbarFrame frame;
    private TaskbarPlacement layout;
    private nint overlay;
    private IReadOnlyList<TaskbarDevice> devices = [];
    private ThemePalette? palette;
    private Window? tip;
    private TaskbarDevice? showing;
    private int? candidate;
    private long entered;

    internal TaskbarPointer() => timer.Tick += Check;

    internal static Window CreateWindow(string title, FrameworkElement content) => new()
    {
        Title = title, Content = content, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
        WindowStartupLocation = WindowStartupLocation.Manual, AllowsTransparency = true, Background = Brushes.Transparent,
        Topmost = true, ShowInTaskbar = false, ShowActivated = false, Focusable = false
    };

    internal void Attach(nint handle, TaskbarFrame bar, TaskbarPlacement placement, IReadOnlyList<TaskbarDevice> items, ThemePalette theme)
    {
        if (frame.Handle != bar.Handle || overlay != handle) Detach();
        if (layout != placement || frame.AtTop != bar.AtTop || frame.Dpi != bar.Dpi ||
            candidate is int slot && (slot >= items.Count || devices[slot].Id != items[slot].Id))
            Dismiss();
        else if (showing != null && candidate is int index && tip?.Content is TaskbarDetail detail &&
            (showing != items[index] || palette != theme))
        {
            showing = items[index];
            detail.Display(showing, theme, bar.AtTop);
        }
        overlay = handle;
        frame = bar;
        layout = placement;
        devices = items;
        palette = theme;
        activation ??= TaskbarNative.WatchActivation(bar.Handle, OnActivation);
        timer.Start();
    }

    // WinEvent is delivered on the registering dispatcher. Defer until the shell finishes its Z-order change.
    private void OnActivation()
    {
        if (timer.Dispatcher.HasShutdownStarted || restorePending?.Status == DispatcherOperationStatus.Pending) return;
        restorePending = timer.Dispatcher.InvokeAsync(() =>
        {
            if (overlay == 0) return;
            Restore();
            // Explorer may reorder the bar again after the foreground event. Check the next
            // few frames only, then go back to the low-rate hover check.
            settlingUntil = Environment.TickCount64 + 200;
            timer.Interval = ActivationInterval;
        }, DispatcherPriority.Send);
    }

    private void Restore()
    {
        if (overlay != 0) TaskbarNative.RestoreAboveBar(frame.Handle, overlay);
    }

    private void Check(object? sender, EventArgs e)
    {
        if (overlay == 0) return;
        var interval = candidate.HasValue ? HoverInterval : NormalInterval;
        if (timer.Interval != interval && Environment.TickCount64 >= settlingUntil)
            timer.Interval = interval;
        Restore(); // Also handles repeated clicks while Explorer already has focus.
        var index = TaskbarLayout.HitTest(layout, frame.Dpi, TaskbarNative.HoverOffset(frame.Handle, layout.Bounds));
        if (index is not int slot)
        {
            if (candidate != null) Dismiss();
            return;
        }
        if (candidate != slot)
        {
            bool switching = showing != null;
            Dismiss();
            candidate = slot;
            entered = Environment.TickCount64;
            if (entered >= settlingUntil) timer.Interval = HoverInterval;
            if (!switching) return;
        }
        else if (showing != null || Environment.TickCount64 - entered < 220) return;
        try
        {
            // Do not open a card over fullscreen content or during a monitor change.
            if (TaskbarNative.Read() is not { } live || live with { Foreground = frame.Foreground } != frame) return;
            tip ??= CreateWindow("PeriDock · 电量详情", new TaskbarDetail());
            var item = devices[slot];
            ((TaskbarDetail)tip.Content).Display(item, palette!, frame.AtTop);
            var handle = new WindowInteropHelper(tip).EnsureHandle();
            if (!TaskbarNative.Place(handle, TaskbarLayout.Detail(frame, layout, slot))) { Dismiss(); return; }
            tip.Show();
            showing = item;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception)
        {
            Dismiss();
        }
    }

    private void Dismiss()
    {
        candidate = null;
        showing = null;
        if (tip?.IsVisible == true) tip.Hide();
    }

    internal void Detach()
    {
        timer.Stop();
        restorePending?.Abort();
        restorePending = null;
        timer.Interval = NormalInterval;
        activation?.Dispose();
        activation = null;
        overlay = 0;
        devices = [];
        Dismiss();
        tip?.Close();
        tip = null;
    }

    public void Dispose()
    {
        Detach();
        timer.Tick -= Check;
    }
}
