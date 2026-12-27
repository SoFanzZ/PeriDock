using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.Shell;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;

namespace PeriDock.Benchmarks;

// No visible window, pointer movement, hardware, profile or shell modification.
// Use a fresh process per phase. Replay three synthetic devices and deterministic
// pointer entries. Shell geometry is queried read-only where Explorer is accessible.
internal static class TaskbarBenchmark
{
    internal static void Run(string mode, int seconds)
    {
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/PeriDock;component/Theme.xaml")
            });
            if (seconds > 12)
            {
                Console.WriteLine("Warm-up (exclude from results)");
                Measure(mode, 12);
                Console.WriteLine("Measured phase");
            }
            Measure(mode, seconds);
        }
        finally { app.Shutdown(); }
    }

    private static void Draw(FrameworkElement ui, RenderTargetBitmap target)
    {
        var size = new Size(target.Width, target.Height);
        ui.Measure(size);
        ui.Arrange(new Rect(size));
        ui.UpdateLayout();
        target.Clear();
        target.Render(ui);
    }

    private static void Measure(string mode, int seconds)
    {
        var palette = ThemePalette.For(ColorTheme.Graphite);
        TaskbarDevice[] devices =
        [
            new("m", "合成鼠标", DeviceKind.Mouse, 65, ChargeState.Discharging, false, false, LinkKind.Receiver),
            new("k", "合成键盘", DeviceKind.Keyboard, 100, ChargeState.Full, false, false, LinkKind.BluetoothLE),
            new("h", "合成耳机", DeviceKind.Headset, 9, ChargeState.Unknown, true, true, LinkKind.Bluetooth)
        ];
        var layout = TaskbarLayout.Fit(new(0, 0, 198, 40), 96, 3)!.Value;
        var strip = new TaskbarStrip();
        var detail = new TaskbarDetail();
        var barTarget = new RenderTargetBitmap(layout.Bounds.Width, layout.Bounds.Height, 96, 96, PixelFormats.Pbgra32);
        var tipTarget = new RenderTargetBitmap(284, 120, 96, 96, PixelFormats.Pbgra32);
        void Paint(int i)
        {
            detail.Display(devices[i], palette, false);
            Draw(detail, tipTarget);
        }
        strip.Display(devices, layout, palette);
        Draw(strip, barTarget);
        for (int i = 0; i < devices.Length; i++) Paint(i);
        var scan = new TaskbarScan(TimeProvider.System, static (frame, sample) =>
            Task.Run(() => TaskbarService.Locate(frame, sample)));
        int nativeFrames = 0, scans = 0, checks = 0, failedScans = 0;
        var appFrame = new DispatcherFrame();
        var watch = new Stopwatch();
        var geometry = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        long nextScan = 0;
        geometry.Tick += async (_, _) =>
        {
            if (TaskbarNative.Read() is not { } frame) return;
            nativeFrames++;
            if (watch.ElapsedMilliseconds < nextScan || !scan.CanRetry) return;
            nextScan = watch.ElapsedMilliseconds + 10000;
            scans++;
            try
            {
                if (await scan.ReadAsync(frame, false) == null) failedScans++;
            }
            catch (Exception) { failedScans++; }
        };
        var pointer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TaskbarPointer.NormalInterval };
        List<long> delays = [];
        int? candidate = null;
        bool shown = false;
        long entered = 0;
        pointer.Tick += (_, _) =>
        {
            checks++;
            long now = watch.ElapsedMilliseconds;
            int? offset = mode == "hover" && now % 4000 < 2000 ? (int)(now / 4000 % 3) * layout.ItemWidth + 8 : null;
            int? slot = TaskbarLayout.HoverTarget(layout, 96, offset, devices.Length);
            if (slot != candidate)
            {
                candidate = slot;
                shown = false;
                entered = now;
                pointer.Interval = slot.HasValue ? TaskbarPointer.HoverInterval : TaskbarPointer.NormalInterval;
            }
            if (shown || slot == null || now - entered < TaskbarPointer.DwellMilliseconds) return;
            Paint(slot.Value);
            shown = true;
            delays.Add(watch.ElapsedMilliseconds - now / 4000 * 4000);
        };
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        end.Tick += (_, _) => appFrame.Continue = false;
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        using var process = Process.GetCurrentProcess();
        long initial = process.PrivateMemorySize64;
        long working = process.WorkingSet64;
        int handles = process.HandleCount;
        long allocated = GC.GetTotalAllocatedBytes();
        int collections = GC.CollectionCount(2);
        var cpu = process.TotalProcessorTime;
        watch.Start();
        if (mode != "off") { geometry.Start(); pointer.Start(); }
        end.Start();
        try { Dispatcher.PushFrame(appFrame); }
        finally { end.Stop(); geometry.Stop(); pointer.Stop(); }
        watch.Stop();
        process.Refresh();
        double share = (process.TotalProcessorTime - cpu).TotalSeconds * 100 / (Environment.ProcessorCount * watch.Elapsed.TotalSeconds);
        long bytes = GC.GetTotalAllocatedBytes() - allocated;
        double kilobytesPerSecond = bytes / 1024d / watch.Elapsed.TotalSeconds;
        delays.Sort();
        long p95 = delays.Count > 0 ? delays[(int)Math.Ceiling(delays.Count * 0.95) - 1] : 0;
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"mode={mode} seconds={watch.Elapsed.TotalSeconds:F2} cpuPct={share:F5} privateMiB={initial / 1048576d:F2}->{process.PrivateMemorySize64 / 1048576d:F2} " +
            $"workingMiB={working / 1048576d:F2}->{process.WorkingSet64 / 1048576d:F2} allocatedKiBps={kilobytesPerSecond:F2} gen2={GC.CollectionCount(2) - collections} " +
            $"handles={handles}->{process.HandleCount} ticks={checks} frames={nativeFrames} scans={scans} failedScans={failedScans} tips={delays.Count} p95ms={p95}"));
        if (mode == "hover" && delays.Count == 0) throw new InvalidOperationException("No hover events.");
    }
}
