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

    private static DeviceCard[] Frame(int index, bool bound, bool usb, bool details)
    {
        var now = Start.AddSeconds(index * 30);
        var at = Start.AddMinutes(index / 6 * 3);
        var channels = Enumerable.Range(1, 5).Select(n =>
        {
            var endpoint = new Endpoint(new($"fixture{n}", LinkKind.BluetoothLE), $"合成回放 {n}",
                DeviceKind.Mouse, LinkState.Online);
            if (usb)
                endpoint = endpoint with
                {
                    Key = new($"fixture{n}", LinkKind.Receiver, 1),
                    Interfaces = [new("status", 0xeeee, 1, 1, 0, 0xff12, 1, 33, 33, 0)]
                };
            var data = new Telemetry();
            data.Apply(Observation.Report(new Cell(Cell.Main, 20 + n * 12 - index / 6, null,
                usb ? Origin.VendorHid : Origin.Gatt, at, at, ChargeState.NotCharging)), now);
            return data.View(endpoint, false, now);
        });
        if (!bound) return DeviceLayout.Cards(channels, new()).ToArray();
        // Replay the same five readings with a disconnected receiver and a saved
        // but currently absent cable for each device. Rebuild the snapshots every time.
        var settings = new Preferences();
        var routes = new List<ChannelView>();
        foreach (var channel in channels)
        {
            var device = channel.Device;
            var receiver = device with { Key = new(device.BusId + "-r", LinkKind.Receiver), Connection = LinkState.Offline };
            var cable = new ChannelKey(device.BusId + "-c", LinkKind.Cable);
            settings.Groups[device.Id] = settings.Groups[receiver.Id] = settings.Groups[cable.Id] = device.Id;
            routes.Add(channel);
            if (details)
                routes.Add(new(receiver with { Connection = LinkState.Unknown, PreviewProtocol = true, UsbMatch = UsbMatch.Preview },
                    LinkState.Unknown, Failure.PreviewDisabled, [], [], false)
                    { ReadingMode = ReadingMode.Disabled, CanRememberReading = true });
            else
                routes.Add(new(receiver, LinkState.Offline, Failure.Disconnected, [], [], false));
        }
        return DeviceLayout.Cards(routes, settings).ToArray();
    }

    internal static void Run(bool render, bool bound, bool usb, bool details, bool lifecycle = false)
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
                if (details) Console.WriteLine("Editing a three-mode device with a second member eligible for manual reading.");
                else if (bound) Console.WriteLine("Each row has three bound transports, one online, one offline, one absent.");
                if (usb) Console.WriteLine("Recreate identical USB descriptor arrays every frame.");
                if (lifecycle) MeasureLifecycle(vm, (FrameworkElement)window.Content, target!);
                else Measure(vm, (FrameworkElement)window.Content, target, bound, usb, details);
            }
            finally
            {
                window.AllowClose = true;
                window.Close();
            }
        }
        finally { app.Shutdown(); }
    }

    private static void MeasureLifecycle(PanelViewModel vm, FrameworkElement root, RenderTargetBitmap target)
    {
        var frames = Enumerable.Range(0, 120).Select(i => Frame(i, true, false, false)
            .Select(c => c with { Options = c.Options with { ShowOnTaskbar = true } }).ToArray()).ToArray();
        var presence = new TaskbarPresence();
        using var process = Process.GetCurrentProcess();
        Console.WriteLine("Simulated foreground and hidden refresh paths. Shared selection only, no shell or device I/O.");
        Console.WriteLine("phase,snapshots,cpuMs,allocatedMiB,workingSetMiB,privateMiB,handles");
        foreach (string phase in new[] { "warmup", "foreground", "hidden", "reopened", "hidden" })
        {
            process.Refresh();
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            var cpu = process.TotalProcessorTime;
            for (int i = 0; i < frames.Length; i++)
            {
                if (presence.Select(frames[i], false, true, Environment.TickCount64).Count != 5)
                    throw new InvalidOperationException("Unexpected selection.");
                if (phase == "hidden") continue;
                vm.Display(frames[i], Start.AddSeconds(i * 30), false);
                root.Measure(new Size(430, 570));
                root.Arrange(new Rect(0, 0, 430, 570));
                root.UpdateLayout();
                root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                target.Clear();
                target.Render(root);
            }
            process.Refresh();
            var elapsed = process.TotalProcessorTime - cpu;
            long delta = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{phase},{frames.Length},{elapsed.TotalMilliseconds:F1},{delta / 1048576.0:F3},{process.WorkingSet64 / 1048576.0:F1},{process.PrivateMemorySize64 / 1048576.0:F1},{process.HandleCount}"));
        }
    }

    private static void Measure(PanelViewModel vm, FrameworkElement root, RenderTargetBitmap? target, bool bound, bool usb, bool details)
    {
        var frames = Enumerable.Range(0, 120).Select(i => Frame(i, bound, usb, details)).ToArray();
        if (bound && frames.Any(frame => frame.Any(card => card.BoundConnections.Count != 3 || card.Channels.Count != 2)))
            throw new InvalidOperationException("Missing binding in replay.");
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
                if (details && i == 0 && pass == 0)
                {
                    vm.Open(frames[i][0].Id);
                    vm.Alias = "正在编辑";
                }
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
            if (details && (vm.Selected?.Percent != 13 || vm.BoundModes.Count != 3 ||
                vm.BoundReadingControls.Count != 1 || vm.Alias != "正在编辑"))
                throw new InvalidOperationException("Stale details or lost edits.");
        }
    }
}
