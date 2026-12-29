using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using Forms = System.Windows.Forms;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.Shell;

// The UI thread owns the overlay. Shell geometry changes independently of device sampling.
internal sealed class TaskbarService : IDisposable
{
    private static readonly SolidColorBrush AdjustmentSurface = new(Color.FromArgb(38, 128, 128, 128));
    private readonly Action statusChanged;
    internal TaskbarDisplayStatus Status { get; private set; } = TaskbarDisplayStatus.Locating;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<TaskbarDevice> devices = [];
    private IReadOnlyList<TaskbarDevice> live = [];
    private IReadOnlyList<TaskbarDevice>? shown;
    private ThemePalette? theme;
    private Window? window;
    private readonly TaskbarPointer pointer;
    private TaskbarFrame? current;
    private PixelRect? gap;
    private TaskbarPlacement? last;
    private bool transparent;
    private int? background;
    private TaskbarInk? currentInk;
    private readonly TaskbarScan scan = new(TimeProvider.System, static (frame, sample) =>
        Task.Run(() => Locate(frame, sample)));
    private long nextScan;
    private int generation;
    private bool disposed;

    private readonly Action<int>? moved;
    private TaskbarPreferences placement = new();
    private bool adjustable;
    private int? dragOffset;

    internal TaskbarService(Action statusChanged, Action<int>? moved = null,
        Func<TaskbarDevice, ViewModels.Trend?>? readHistory = null)
    {
        this.statusChanged = statusChanged;
        this.moved = moved;
        pointer = new TaskbarPointer(readHistory);
        timer.Tick += Tick;
    }

    internal void HistoryChanged(bool clear = false) => pointer.HistoryChanged(clear);

    private void SetStatus(TaskbarDisplayStatus value)
    {
        if (Status == value) return;
        Status = value;
        statusChanged();
    }

    internal void SetPlacement(TaskbarPreferences value, bool unlocked)
    {
        if (disposed || !value.IsValid || placement == value && adjustable == unlocked) return;
        bool changedScreen = placement.Display != value.Display;
        bool lockChanged = adjustable != unlocked;
        bool layoutChanged = placement.Style != value.Style || placement.ShowPercentage != value.ShowPercentage ||
            placement.Density != value.Density || placement.KeepNumbers != value.KeepNumbers;
        placement = value;
        adjustable = unlocked;
        if (!timer.IsEnabled) return;
        if (changedScreen)
        {
            generation++;
            current = null;
            nextScan = 0;
            Hide(new("正在调整显示器…", "正在调整"));
        }
        // A narrower style may now fit after Hide cleared the previously checked gap.
        if (layoutChanged && gap == null) nextScan = 0;
        if (lockChanged)
        {
            pointer.Detach();
            EndDrag();
        }
        // A slider move only changes the offset inside the already checked gap.
        if (current is { } frame && gap != null && !changedScreen) Present(frame);
        else Tick(null, EventArgs.Empty);
    }

    private PixelRect? Target()
    {
        if (placement.Display == null) return null;
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s =>
            string.Equals(s.DeviceName, placement.Display, StringComparison.OrdinalIgnoreCase));
        if (screen == null) return null; // unplugged, temporarily use primary
        var b = screen.Bounds;
        return new PixelRect(b.X, b.Y, b.Width, b.Height);
    }

    private Window MakeWindow()
    {
        var host = TaskbarPointer.CreateWindow("PeriDock · 任务栏电量", new TaskbarStrip());
        host.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!adjustable || last == null || !host.CaptureMouse()) return;
            dragOffset = (int)Math.Round(e.GetPosition(host).X * VisualTreeHelper.GetDpi(host).DpiScaleX);
            e.Handled = true;
        };
        host.PreviewMouseMove += (_, e) =>
        {
            if (!adjustable || !host.IsMouseCaptured || dragOffset is not int offset ||
                last is not { } layout || gap is not { } free) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndDrag(); return; }
            int x = (int)Math.Round(host.PointToScreen(e.GetPosition(host)).X) - offset;
            moved?.Invoke(TaskbarLayout.DragPosition(free, layout.Bounds, x, placement.Position));
        };
        host.PreviewMouseLeftButtonUp += (_, _) => EndDrag();
        host.LostMouseCapture += (_, _) => dragOffset = null;
        return host;
    }

    private void EndDrag()
    {
        dragOffset = null;
        if (window?.IsMouseCaptured == true) window.ReleaseMouseCapture();
    }

    internal void SetTransparent(bool enabled)
    {
        if (disposed || transparent == enabled) return;
        transparent = enabled;
        if (!timer.IsEnabled) return;
        if (enabled) nextScan = 0;
        Tick(null, EventArgs.Empty);
    }

    internal static TaskbarGap Locate(TaskbarFrame frame, bool sample)
    {
        var area = TaskbarLocator.FindGap(frame);
        if (!sample || area is not { } space) return new(area, null);
        return new(area, TaskbarNative.SampleBackground(frame, space) ?? TaskbarInk.FallbackBackground());
    }

    private TaskbarInk? Ink
    {
        get
        {
            if (!transparent || background is not int rgb) return null;
            bool highContrast = SystemParameters.HighContrast;
            if (!highContrast && currentInk?.Background == rgb) return currentInk;
            return TaskbarInk.ForBackground(rgb, highContrast);
        }
    }

    internal void Update(IReadOnlyList<TaskbarDevice> selection, ThemePalette palette)
    {
        if (disposed) return;
        if (selection.Count == 0)
        {
            if (timer.IsEnabled) Stop();
            return;
        }
        if (selection.SequenceEqual(devices) && theme == palette) return;
        if (gap == null && selection.Count < devices.Count) nextScan = 0;
        devices = selection;
        live = devices.Any(d => d.WaitingForLink) ? devices.Where(d => !d.WaitingForLink).ToArray() : devices;
        theme = palette;
        last = null;
        timer.Start();
        Tick(null, EventArgs.Empty);
    }

    private async void Tick(object? sender, EventArgs args)
    {
        if (disposed || devices.Count == 0) return;
        try
        {
            var target = Target();
            var frame = placement.MirrorDisplays && placement.Display != null && target == null
                ? null : TaskbarNative.Read(target);
            if (frame == null)
            {
                if (current != null) generation++;
                current = null;
                Hide(TaskbarDisplayStatus.Unavailable);
                return;
            }
            long now = Environment.TickCount64;
            if (current != frame)
            {
                if (!TaskbarScan.SameGeometry(current, frame.Value))
                {
                    generation++;
                    Hide(TaskbarDisplayStatus.Locating);
                    nextScan = 0;
                }
                else
                {
                    // Reassert z-order on taskbar clicks without rebuilding device tiles.
                    if (gap != null && last != null) Present(frame.Value);
                    nextScan = scan.CanRescanOnFocus ? 0 : Math.Min(nextScan, now + 2000);
                }
                current = frame;
            }
            // On a change of selection, remove invalid readings before waiting on Explorer.
            if (gap.HasValue && last == null) Present(frame.Value);
            else if (window?.Content is TaskbarStrip strip)
            {
                var ink = Ink;
                if (currentInk != ink)
                {
                    strip.ApplyStyle(theme!, ink);
                    currentInk = ink;
                }
            }
            if (now < nextScan || !scan.CanRetry) return;
            int epoch = generation;
            bool sample = transparent;
            TaskbarGap? result;
            try { result = await scan.ReadAsync(frame.Value, sample); }
            catch (Exception) when (disposed || generation != epoch) { return; }
            if (disposed || generation != epoch) return;
            if (result is not { } found)
            {
                Hide(TaskbarDisplayStatus.SlowExplorer);
                return;
            }
            if (!TaskbarScan.SameGeometry(TaskbarNative.Read(Target()), frame.Value)) return;
            nextScan = transparent && !sample ? 0 : now + 10000;
            gap = found.Area;
            if (found.Background.HasValue) background = found.Background;
            Present(frame.Value);
        }
        catch (Exception)
        {
            if (disposed || devices.Count == 0) return;
            // Explorer may be mid-restart or its accessibility provider may be unavailable.
            nextScan = Environment.TickCount64 + 10000;
            Hide(TaskbarDisplayStatus.Unavailable);
        }
    }

    private void Present(TaskbarFrame frame)
    {
        var selected = devices;
        if (gap is { } area && !TaskbarLayout.HasRoomForWaiting(area, frame.Dpi, devices.Count, live.Count, placement))
            selected = live;
        if (gap is not { } space || TaskbarLayout.FitAdaptive(space, frame.Dpi, selected.Count, placement) is not { } layout)
        {
            Hide(TaskbarDisplayStatus.NoSpace);
            return;
        }
        window ??= MakeWindow();
        window.Cursor = adjustable ? Cursors.SizeWE : Cursors.Arrow;
        window.Background = adjustable ? AdjustmentSurface : Brushes.Transparent;
        var strip = (TaskbarStrip)window.Content;
        var ink = Ink;
        if (shown != selected || last is not { } before || !before.SameTileLayout(layout))
            strip.Display(selected, layout, theme!, ink);
        else if (currentInk != ink) strip.ApplyStyle(theme!, ink);
        shown = selected;
        currentInk = ink;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (!TaskbarNative.Place(handle, layout.Bounds, adjustable))
        {
            Hide(TaskbarDisplayStatus.Unavailable);
            return;
        }
        if (!window.IsVisible) window.Show();
        if (!adjustable) pointer.Attach(handle, frame, layout, selected, theme!);
        last = layout;
        if (placement.Display != null && Target() == null)
        {
            if (placement.MirrorDisplays) Hide(TaskbarDisplayStatus.Unavailable);
            else SetStatus(new("所选屏幕已断开，暂时使用主屏。重新连接后自动恢复。"));
            return;
        }
        SetStatus(new(layout.InlineOverflow ? $"仅够显示一台。悬停可查看其余 {selected.Count - 1} 台。" :
            layout.VisibleCount < selected.Count ? $"正在显示 {layout.VisibleCount} 台，另有 {selected.Count - layout.VisibleCount} 台折叠。" :
            !layout.ShowPercentage && placement.ShowPercentage ? $"空间有限，已显示 {selected.Count} 台图标。悬停查看数字。" :
            selected.Count > live.Count ? $"正在显示 {live.Count} 台电量，另有 {selected.Count - live.Count} 台等待更新。" :
            $"正在任务栏显示 {selected.Count} 台，仅显示有效电量。"));
    }

    private void Hide(TaskbarDisplayStatus message)
    {
        EndDrag();
        background = null;
        currentInk = null;
        gap = null;
        last = null;
        pointer.Detach();
        if (window?.IsVisible == true) window.Hide();
        SetStatus(message);
    }

    private void Stop()
    {
        EndDrag();
        timer.Stop();
        generation++;
        current = null;
        background = null;
        currentInk = null;
        gap = null;
        last = null;
        shown = null;
        devices = live = [];
        Status = TaskbarDisplayStatus.Locating;
        pointer.Detach();
        window?.Close();
        window = null;
    }

    public void Dispose()
    {
        disposed = true;
        timer.Tick -= Tick;
        Stop();
        pointer.Dispose();
    }
}
