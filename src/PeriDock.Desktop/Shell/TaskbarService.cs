using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Windows.Shell;

namespace PeriDock.Desktop.Shell;

// The UI thread owns the overlay. Shell geometry changes independently of device sampling.
internal sealed class TaskbarService : IDisposable
{
    private const string Unavailable = "任务栏暂不可用。请使用主屏横向任务栏并关闭自动隐藏。";
    private const string NoSpace = "暂未找到安全空位，任务栏有空间后会自动显示。";
    private readonly Action<string> status;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private IReadOnlyList<TaskbarDevice> devices = [];
    private ThemePalette? theme;
    private Window? window;
    private readonly TaskbarPointer pointer = new();
    private TaskbarFrame? current;
    private PixelRect? gap;
    private TaskbarPlacement? last;
    private bool transparent;
    private int? background;
    private TaskbarInk? currentInk;
    private long nextScan, scanStarted;
    private int generation;
    private bool scanning, disposed;

    internal TaskbarService(Action<string> status)
    {
        this.status = status;
        timer.Tick += Tick;
    }

    internal void SetTransparent(bool enabled)
    {
        if (disposed || transparent == enabled) return;
        transparent = enabled;
        if (!timer.IsEnabled) return;
        if (enabled) nextScan = 0;
        Tick(null, EventArgs.Empty);
    }

    private static (PixelRect? Gap, int? Background) Locate(TaskbarFrame frame, bool sample)
    {
        var area = TaskbarLocator.FindGap(frame);
        if (!sample || area is not { } space) return (area, null);
        return (area, TaskbarNative.SampleBackground(frame, space) ?? TaskbarInk.FallbackBackground());
    }

    private TaskbarInk? Ink => transparent && background is int rgb
        ? TaskbarInk.ForBackground(rgb, SystemParameters.HighContrast) : null;

    internal void Update(IReadOnlyList<DeviceCard> cards, bool paused, ThemePalette palette)
    {
        if (disposed) return;
        var selection = TaskbarDevices.Select(cards, paused);
        if (selection.Count == 0)
        {
            if (timer.IsEnabled) Stop();
            status(paused ? "监控已暂停，任务栏电量已收起。" : "等待已选设备上线并提供有效电量。");
            return;
        }
        if (selection.SequenceEqual(devices) && theme == palette) return;
        devices = selection;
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
            var frame = TaskbarNative.Read();
            if (frame == null)
            {
                current = null;
                Hide(Unavailable);
                return;
            }
            long now = Environment.TickCount64;
            if (current != frame)
            {
                if (current is not { } previous || previous with { Foreground = frame.Value.Foreground } != frame)
                    Hide("正在定位任务栏…");
                current = frame;
                nextScan = 0;
            }
            // On a change of selection, remove invalid readings before waiting on Explorer.
            if (scanning && now - scanStarted > 3000) Hide(NoSpace);
            else if (gap.HasValue && last == null) Present(frame.Value);
            else if (window?.Content is TaskbarStrip strip && currentInk != Ink)
            {
                currentInk = Ink;
                strip.ApplyStyle(theme!, currentInk);
            }
            if (scanning || now < nextScan) return;
            // Keep at most one UIA call in flight, even if Explorer stops responding.
            int epoch = generation;
            scanning = true;
            scanStarted = now;
            bool sample = transparent;
            (PixelRect? Gap, int? Background) found;
            try { found = await Task.Run(() => Locate(frame.Value, sample)); }
            finally { scanning = false; }
            if (disposed || generation != epoch || frame != current || frame != TaskbarNative.Read()) return;
            nextScan = transparent && !sample ? 0 : now + 10000;
            gap = Environment.TickCount64 - now > 3000 ? null : found.Gap;
            if (found.Background.HasValue) background = found.Background;
            Present(frame.Value);
        }
        catch (Exception)
        {
            if (disposed || devices.Count == 0) return;
            // Explorer may be mid-restart or its accessibility provider may be unavailable.
            nextScan = Environment.TickCount64 + 10000;
            Hide(Unavailable);
        }
    }

    private void Present(TaskbarFrame frame)
    {
        if (gap is not { } space || TaskbarLayout.Fit(space, frame.Dpi, devices.Count) is not { } layout)
        {
            Hide(NoSpace);
            return;
        }
        window ??= TaskbarPointer.CreateWindow("PeriDock · 任务栏电量", new TaskbarStrip());
        var strip = (TaskbarStrip)window.Content;
        var ink = Ink;
        if (layout != last) strip.Display(devices, layout, theme!, ink);
        else if (currentInk != ink) strip.ApplyStyle(theme!, ink);
        currentInk = ink;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (!TaskbarNative.Place(handle, layout.Bounds))
        {
            Hide(Unavailable);
            return;
        }
        if (!window.IsVisible) window.Show();
        pointer.Attach(handle, frame, layout, devices, theme!);
        last = layout;
        status(layout.VisibleCount == devices.Count ? $"正在任务栏显示 {devices.Count} 台，仅显示有效电量。" :
            $"正在显示 {layout.VisibleCount} 台，另有 {devices.Count - layout.VisibleCount} 台因空间不足折叠。");
    }

    private void Hide(string message)
    {
        background = null;
        currentInk = null;
        gap = null;
        last = null;
        pointer.Detach();
        if (window?.IsVisible == true) window.Hide();
        status(message);
    }

    private void Stop()
    {
        timer.Stop();
        generation++;
        current = null;
        background = null;
        currentInk = null;
        gap = null;
        last = null;
        devices = [];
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
