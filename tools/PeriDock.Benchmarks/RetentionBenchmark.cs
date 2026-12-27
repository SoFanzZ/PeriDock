using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop;
using PeriDock.Desktop.ViewModels;

namespace PeriDock.Benchmarks;

// Off-screen WPF only. Collections below are a benchmark instrument, never
// requested by the shipping application. No persistent files or device queries.
internal static class RetentionBenchmark
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1000);
    private static readonly Size Size = new(430, 570);

    internal static void Run()
    {
        App.ConfigureRendering();
        var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/PeriDock;component/Theme.xaml")
            });
            var ep = new Endpoint(new("synthetic", LinkKind.Receiver), "Synthetic mouse", DeviceKind.Mouse, LinkState.Online);
            var cell = new Cell(Cell.Main, 64, null, Origin.VendorHid, Now, Now, ChargeState.Discharging);
            MeasureTelemetry(ep, cell);
            RecordedCell[] cells = [new(cell, Now)];
            var cards = DeviceLayout.Cards([new(ep, LinkState.Online, Failure.None, cells, cells, false)], new());
            var initial = new BatteryHistory(null, Now, 30);
            initial.Observe(cards, Now, 30);
            var indexed = initial.Snapshot();
            indexed.Series[indexed.Series.Keys.Single()] = Enumerable.Range(0, 4321).Select(i =>
                new HistoryPoint(Now.ToUnixTimeSeconds() - (4320 - i) * 600L, (byte)(100 - i % 80),
                    Phase.Discharging, Origin.VendorHid, i % 80 == 0)).ToArray();
            var book = new BatteryHistory(indexed, Now, 30);
            ReadWindows(book, ep.Id);
            var vm = new PanelViewModel();
            vm.SetHistory(book, true, 30);
            vm.Display(cards, Now, false);
            vm.Working(false);
            vm.HistoryRangeIndex = 2;
            using var process = Process.GetCurrentProcess();
            List<WeakReference> windows = [], trends = [];
            Console.WriteLine("pass,cycles,liveWindows,liveTrends,managedMiB,privateMiB,workingMiB,handles");
            for (int pass = 0; pass < 4; pass++)
            {
                Exercise(vm, cards[0].Id, windows, trends);
                for (int n = 0; n < 3; n++)
                {
                    Drain();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                process.Refresh();
                int liveWindows = windows.Count(w => w.IsAlive), liveTrends = trends.Count(t => t.IsAlive);
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{pass},{trends.Count},{liveWindows},{liveTrends},{GC.GetTotalMemory(false)/1048576d:F2},{process.PrivateMemorySize64/1048576d:F2},{process.WorkingSet64/1048576d:F2},{process.HandleCount}"));
            }
            GC.KeepAlive(vm);
        }
        finally { app.Shutdown(); }
    }

    // UI and reminders inspect one snapshot per channel, including channels
    // that have not changed since another peripheral published its status.
    private static void MeasureTelemetry(Endpoint ep, Cell cell)
    {
        var samples = new Telemetry();
        samples.Apply(Observation.Report(cell), Now);
        for (int i = 0; i < 1000; i++) _ = samples.View(ep, false, Now).Percent;
        const int count = 100_000;
        long before = GC.GetAllocatedBytesForCurrentThread();
        int total = 0;
        for (int i = 0; i < count; i++) total += samples.View(ep, false, Now).Percent ?? 0;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (total != count * 64) throw new InvalidOperationException("Repeated reading changed.");
        Console.WriteLine(FormattableString.Invariant($"channelSnapshots={count} bytesPerSnapshot={bytes / (double)count:F2}"));
    }

    private static void ReadWindows(BatteryHistory book, string id)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            int points = 0;
            for (int i = 0; i < 1000; i++)
            {
                points += book.For(id, Cell.Main, Now.AddDays(-1), Now).Count;
                points += book.For(id, Cell.Main, Now.AddDays(-30), Now).Count;
            }
            if (points != 4_466_000) throw new InvalidOperationException("Incorrect window size.");
            double allocated = (GC.GetAllocatedBytesForCurrentThread() - bytes) / 1048576d;
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"ranges=2000 pass={pass} points={points} uiAllocatedMiB={allocated:F2} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F1}"));
        }
    }

    private static void Drain() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Exercise(PanelViewModel vm, string id, List<WeakReference> windows, List<WeakReference> charts)
    {
        var window = new MainWindow(vm);
        windows.Add(new(window));
        try
        {
            var root = (FrameworkElement)window.Content;
            void Layout()
            {
                root.Measure(Size);
                root.Arrange(new Rect(Size));
                root.UpdateLayout();
                Drain();
            }
            for (int i = 0; i < 8; i++)
            {
                vm.Open(id);
                Layout();
                if (vm.Chart is not { Points.Count: 4321 } trend) throw new InvalidOperationException("No history.");
                charts.Add(new(trend));
                vm.Navigate();
                Layout();
            }
        }
        finally
        {
            window.AllowClose = true;
            window.Close();
        }
    }
}
