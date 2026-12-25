using System.Diagnostics;
using System.Globalization;

namespace PeriDock.Benchmarks;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.WriteLine("Synthetic workload only. No peripheral access or hardware results.");
        try
        {
            switch (args)
            {
                case ["--panel"]:
                case ["--panel", "--render"]:
                    PanelBenchmark.Run(args.Length == 2);
                    return 0;
                case ["--soak"]:
                case ["--soak", "--real-time"]:
                    MonitorSoak.RunAsync(args.Length == 2).GetAwaiter().GetResult();
                    return 0;
                case ["--handoff"]:
                case ["--handoff", "--stress"]:
                    ReceiverHandoff.RunAsync(args.Length == 2).GetAwaiter().GetResult();
                    return 0;
                case ["--workers"]:
                case ["--workers", "--hour"]:
                    WorkersAsync(args.Length == 1 ? 8 : 41).GetAwaiter().GetResult();
                    return 0;
                default:
                    Console.WriteLine("PeriDock.Benchmarks --panel [--render] | --workers [--hour] | --soak [--real-time] | --handoff [--stress]");
                    return args is [] or ["--help"] ? 0 : 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.GetType().Name);
            return 1;
        }
    }

    private static async Task WorkersAsync(int rounds)
    {
        using var process = Process.GetCurrentProcess();
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(70));
        Console.CancelKeyPress += Cancel;
        void Cancel(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop.Cancel();
        }

        try
        {
            Console.WriteLine("step,phase,utc,handles,workers,privateBytes,managedBytes,gen0,gen2,osThreads");
            void Record(int step, string phase)
            {
                process.Refresh();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{step},{phase},{DateTimeOffset.UtcNow:O},{process.HandleCount},{ThreadPool.ThreadCount},{process.PrivateMemorySize64},{GC.GetTotalMemory(false)},{GC.CollectionCount(0)},{GC.CollectionCount(2)},{process.Threads.Count}"));
            }

            for (int round = 0; round < rounds; round++)
            {
                if (round > 0) await Task.Delay(TimeSpan.FromSeconds(90), stop.Token).ConfigureAwait(false);
                Record(round, "before");
                using var burst = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                burst.CancelAfter(TimeSpan.FromSeconds(6));
                // Deliberately occupy four workers like short synchronous native calls. No real I/O.
                await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                    Task.Run(() => Thread.Sleep(80), burst.Token))).ConfigureAwait(false);
                Record(round, "after");
            }
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }
}
