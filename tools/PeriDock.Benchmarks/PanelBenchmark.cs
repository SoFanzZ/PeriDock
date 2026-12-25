using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Benchmarks;

// Optional off-screen rendering. Never shows a window, starts the monitor or creates a tray icon.
internal static class PanelBenchmark
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch.AddDays(2000);

    private static DeviceCard[] Frame(int index)
    {
        var now = Start.AddSeconds(index * 30);
        var at = Start.AddMinutes(index / 6 * 3);
        var channels = Enumerable.Range(1, 5).Select(n =>
        {
            var endpoint = new Endpoint(new($"fixture{n}", LinkKind.BluetoothLE), $"合成回放 {n}",
                DeviceKind.Mouse, LinkState.Online);
            var data = new Telemetry();
            data.Apply(Observation.Report(new Cell(Cell.Main, 20 + n * 12 - index / 6, null,
                Origin.Gatt, at, at, ChargeState.NotCharging)), now);
            return data.View(endpoint, false, now);
        });
        return DeviceLayout.Cards(channels, new()).ToArray();
    }

    internal static void Run(bool render)
    {
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/PeriDock;component/Theme.xaml")
            });
            var vm = new PanelViewModel();
            vm.Working(false);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var window = new MainWindow(vm);
            long constructed = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"Synthetic window construction on UI thread: {constructed} bytes allocated."));
            try
            {
                var target = render ? new RenderTargetBitmap(645, 855, 144, 144, PixelFormats.Pbgra32) : null;
                if (target != null) Console.WriteLine("Full-frame WPF rasterization at 150% included.");
                Measure(vm, (FrameworkElement)window.Content, target);
            }
            finally
            {
                window.AllowClose = true;
                window.Close();
            }
        }
        finally { app.Shutdown(); }
    }

    private static void Measure(PanelViewModel vm, FrameworkElement root, RenderTargetBitmap? target)
    {
        var frames = Enumerable.Range(0, 120).Select(Frame).ToArray();
        int changes = 0;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(vm.Rows)) changes++; };
        using var process = Process.GetCurrentProcess();
        Console.WriteLine("pass,frames,listChanges,uiAllocatedMiB,processCpuMs,handles");
        for (int pass = 0; pass < 4; pass++)
        {
            changes = 0;
            var cpu = process.TotalProcessorTime;
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < frames.Length; i++)
            {
                vm.Display(frames[i], Start.AddSeconds(i * 30), false);
                root.Measure(new Size(430, 570));
                root.Arrange(new Rect(0, 0, 430, 570));
                root.UpdateLayout();
                root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                if (target != null)
                {
                    target.Clear();
                    target.Render(root);
                }
            }
            long delta = GC.GetAllocatedBytesForCurrentThread() - bytes;
            var span = process.TotalProcessorTime - cpu;
            process.Refresh();
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{pass},{frames.Length},{changes},{delta / 1048576.0:F3},{span.TotalMilliseconds:F1},{process.HandleCount}"));
            if (changes != (pass == 0 ? 1 : 0) || vm.Rows.Count != 5 || vm.Rows[0].Percent != 13)
                throw new InvalidOperationException("Unexpected row replacement or stale data.");
        }
    }
}
