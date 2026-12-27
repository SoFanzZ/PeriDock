using System.Diagnostics;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Benchmarks;

// The same five physical devices are projected repeatedly. Each bound row
// includes a live Bluetooth reading, an offline radio and an absent cable.
internal static class LayoutBenchmark
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1000);

    public static void Run()
    {
        Console.WriteLine("layout,frames,rows,checksum,milliseconds,bytesPerFrame");
        Measure(false);
        Measure(true);
    }

    private static void Measure(bool bound)
    {
        var prefs = new Preferences();
        var routes = new List<ChannelView>();
        for (int i = 0; i < 5; i++)
        {
            var bt = new Endpoint(new($"fixture-{i}", LinkKind.BluetoothLE), $"Mouse {i}",
                DeviceKind.Mouse, LinkState.Online);
            var sample = new RecordedCell(new(Cell.Main, 40 + i, null, Origin.Gatt, Now, Now,
                ChargeState.Discharging), Now);
            routes.Add(new(bt, LinkState.Online, Failure.None, [sample], [sample], false));
            if (!bound) continue;
            var radio = bt with { Key = new($"radio-{i}", LinkKind.Receiver, 1), Connection = LinkState.Offline };
            var cable = new ChannelKey($"cable-{i}", LinkKind.Cable);
            routes.Add(new(radio, LinkState.Offline, Failure.Disconnected, [], [], false));
            prefs.Groups[bt.Id] = prefs.Groups[radio.Id] = prefs.Groups[cable.Id] = bt.Id;
        }

        int Project(int count)
        {
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                var cards = DeviceLayout.Cards(routes, prefs);
                if (cards.Count != 5) throw new InvalidOperationException("Unexpected device count.");
                for (int row = 0; row < cards.Count; row++)
                {
                    var item = cards[row];
                    if (item.Device.Link != LinkKind.BluetoothLE || item.Percent != 40 + row ||
                        item.BoundConnections.Count != (bound ? 3 : 0) || item.UndiscoveredChannels != (bound ? 1 : 0))
                        throw new InvalidOperationException("Unexpected battery owner or binding.");
                    total += item.Percent.Value;
                }
            }
            return total;
        }

        _ = Project(1000);
        const int frames = 10000;
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        int checksum = Project(frames);
        var elapsed = Stopwatch.GetElapsedTime(start);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        string label = bound ? "bound" : "single";
        Console.WriteLine(FormattableString.Invariant(
            $"{label},{frames},5,{checksum},{elapsed.TotalMilliseconds:F3},{bytes / (double)frames:F2}"));
    }
}
