using System.Diagnostics;
using System.Globalization;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Benchmarks;

// Developer-only scenario. Both modes use the same logical clock. Real time mode also waits between
// steps to exercise idle worker retirement. No Windows inventory, device transport or user profile.
internal static class MonitorSoak
{
    private const int Period = 48;
    private const int Steps = 10 * Period;
    private static readonly Endpoint First = new(new("shared", LinkKind.Receiver, 1), "synthetic", DeviceKind.Mouse, LinkState.Unknown);
    private static readonly Endpoint Second = First with { Key = new("shared", LinkKind.Receiver, 2) };
    private static readonly Endpoint Busy = First with { Key = new("busy", LinkKind.Receiver) };
    private static readonly Endpoint Keyboard = new(new("keys", LinkKind.BluetoothLE), "synthetic", DeviceKind.Keyboard, LinkState.Online);
    private static readonly Endpoint Classic = new(new("audio", LinkKind.Bluetooth), "synthetic", DeviceKind.Headset, LinkState.Online);

    private sealed class Clock : TimeProvider
    {
        public int Minute { get; set; }
        public int Phase => Minute % Period;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddDays(100).AddMinutes(Minute);
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Minute * TimeSpan.TicksPerMinute;

        public Observation Report(int value, Origin source = Origin.VendorHid) =>
            Observation.Report(new Cell(Cell.Main, value, null, source, GetUtcNow(), source == Origin.Windows ? null : GetUtcNow(),
                source == Origin.Windows ? ChargeState.Unknown : ChargeState.Discharging));
    }

    private sealed class Inventory(Clock clock) : IDiscovery
    {
        public event Action? Changed;
        public event Action<DeviceRemoval>? Removed;

        public void UnplugKeyboard()
        {
            Removed?.Invoke(new DeviceRemoval(Keyboard.BusId));
            Changed?.Invoke();
        }

        public Task<ScanResult> ScanAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var audio = Classic with { SystemPercent = 66 - clock.Minute / Period };
            return Task.FromResult(new ScanResult([First, Second, Keyboard, audio, Busy]));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Adapter(Clock clock) : IDeviceAdapter
    {
        private int inFlight, overlaps, leases, opened, closed;
        public int FirstReads, SecondReads, BusyReads, KeyboardReads, ClassicReads;
        public string Protocol => "synthetic-soak";
        public int Collisions => Volatile.Read(ref overlaps);
        public int Opened => Volatile.Read(ref opened);
        public int Closed => Volatile.Read(ref closed);
        public Action<Observation>? Push { get; private set; }
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) =>
            endpoint.Id == Keyboard.Id ? Capability.Percent | Capability.Notifications : Capability.Percent;

        public async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            // Count attempts, including busy and disconnected results. Never
            // infer device traffic from the number of rendered snapshots.
            if (endpoint.Key == First.Key) Interlocked.Increment(ref FirstReads);
            else if (endpoint.Key == Second.Key) Interlocked.Increment(ref SecondReads);
            else if (endpoint.Key == Busy.Key) Interlocked.Increment(ref BusyReads);
            else if (endpoint.Key == Keyboard.Key) Interlocked.Increment(ref KeyboardReads);
            else if (endpoint.Key == Classic.Key) Interlocked.Increment(ref ClassicReads);
            else throw new InvalidOperationException("Unexpected synthetic route.");
            bool shared = endpoint.BusId == First.BusId;
            if (shared && Interlocked.Increment(ref inFlight) != 1) Interlocked.Increment(ref overlaps);
            try
            {
                await Task.Yield();
                cancellationToken.ThrowIfCancellationRequested();
                if (endpoint.Id == Busy.Id && clock.Phase < 8) return Observation.Fault(Failure.Busy);
                if (endpoint.Id == Second.Id && clock.Phase is >= 6 and < 18)
                    return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                if (endpoint.Id == Classic.Id) return clock.Report(endpoint.SystemPercent!.Value, Origin.Windows);
                if (endpoint.Id == Keyboard.Id) return clock.Report(73, Origin.Gatt);
                return clock.Report(endpoint.Id == First.Id && clock.Phase is >= 6 and < 18 ? 18 : 67);
            }
            finally { if (shared) Interlocked.Decrement(ref inFlight); }
        }

        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Interlocked.Increment(ref leases) != 1) Interlocked.Increment(ref overlaps);
            Interlocked.Increment(ref opened);
            Push = update;
            update(clock.Report(72, Origin.Gatt));
            return ValueTask.FromResult<IAsyncDisposable?>(new Lease(this));
        }

        private sealed class Lease(Adapter owner) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                Interlocked.Increment(ref owner.closed);
                Interlocked.Decrement(ref owner.leases);
                return ValueTask.CompletedTask;
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Notifications : INotifications
    {
        public int Count { get; private set; }
        public bool MayInterrupt => true;
        public bool TryNotify(Alert alert)
        {
            Count++;
            return true;
        }
    }

    internal static async Task RunAsync(bool realTime)
    {
        using var process = Process.GetCurrentProcess();
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(Steps + 10));
        void Cancel(object? sender, ConsoleCancelEventArgs args) { args.Cancel = true; stop.Cancel(); }
        Console.CancelKeyPress += Cancel;
        var timer = Stopwatch.StartNew();
        var clock = new Clock();
        var inventory = new Inventory(clock);
        var adapter = new Adapter(clock);
        var notifications = new Notifications();
        var history = new BatteryHistory(null, clock.GetUtcNow());
        void Check(bool ok, string condition)
        {
            if (ok) return;
            Console.Error.WriteLine($"Synthetic step {clock.Minute} failed: {condition}");
            throw new InvalidOperationException();
        }

        try
        {
            Console.WriteLine("mode,step,elapsedSeconds,cpuSeconds,logical,handles,privateBytes,workingSetBytes,managedBytes,gen0,gen2,opened,closed,collisions,alerts,osThreads,poolThreads,firstReads,secondReads,busyReads,keyboardReads,classicReads");
            await using (var monitor = new DeviceMonitor(inventory, [adapter], new(), clock))
            {
                for (int minute = 0; minute <= Steps; minute++)
                {
                    stop.Token.ThrowIfCancellationRequested();
                    var target = TimeSpan.FromMinutes(minute);
                    while (realTime && timer.Elapsed < target)
                    {
                        var delay = Math.Max(1, Math.Ceiling((target - timer.Elapsed).TotalMilliseconds));
                        await Task.Delay(TimeSpan.FromMilliseconds(delay), stop.Token).ConfigureAwait(false);
                    }
                    clock.Minute = minute;
                    Action<Observation>? stale = null;
                    if (clock.Phase == 12)
                    {
                        stale = adapter.Push;
                        inventory.UnplugKeyboard();
                        var detached = monitor.Snapshot();
                        Check(detached.Single(c => c.Device.Id == Keyboard.Id).Percent == null, "removed keyboard");
                        Check(detached.Single(c => c.Device.Id == First.Id).Percent == 18, "unrelated receiver");
                    }
                    if (clock.Phase == 24)
                    {
                        stale = adapter.Push;
                        monitor.Suspend();
                        Check(monitor.Snapshot().All(c => c.Percent == null), "suspension");
                        await monitor.ResumeAsync().ConfigureAwait(false);
                    }
                    else await monitor.RefreshAsync().ConfigureAwait(false);
                    stale?.Invoke(clock.Report(4, Origin.Gatt));
                    var cards = monitor.ReviewReminders(notifications).Cards;
                    history.Observe(cards, clock.GetUtcNow());
                    Check(cards.Count == 5 && adapter.Collisions == 0, "identity or overlapping access");
                    Check(cards.Single(c => c.Device.Id == Keyboard.Id).Percent is 72 or 73, "late update");
                    Check(cards.Single(c => c.Device.Id == First.Id).Percent ==
                        (clock.Phase is >= 6 and < 18 ? 18 : 67), "healthy route cadence");
                    Check(adapter.Opened - adapter.Closed == 1, "single notification lease");
                    Check(notifications.Count == (minute + Period - 6) / Period, "reminder deduplication");
                    if (realTime || clock.Phase == 0)
                    {
                        process.Refresh();
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"{(realTime ? "paced" : "quick")},{minute},{timer.Elapsed.TotalSeconds:F3},{process.TotalProcessorTime.TotalSeconds:F5},{Environment.ProcessorCount},{process.HandleCount},{process.PrivateMemorySize64},{process.WorkingSet64},{GC.GetTotalMemory(false)},{GC.CollectionCount(0)},{GC.CollectionCount(2)},{adapter.Opened},{adapter.Closed},{adapter.Collisions},{notifications.Count},{process.Threads.Count},{ThreadPool.ThreadCount},{adapter.FirstReads},{adapter.SecondReads},{adapter.BusyReads},{adapter.KeyboardReads},{adapter.ClassicReads}"));
                    }
                }
            }
            Check(history.Snapshot().Series.Count == 4, "history includes measured cells only");
            Check(adapter.Opened == 21 && adapter.Closed == 21, "all leases closed");
            // Per-route attempt ceilings measured with this fixture on 89943be.
            // A gain on one route must not mask extra traffic on another.
            if (!realTime)
                Check(adapter.FirstReads is > 0 and <= 161 && adapter.SecondReads is > 0 and <= 131 &&
                    adapter.BusyReads is > 0 and <= 151 && adapter.KeyboardReads is > 0 and <= 40 &&
                    adapter.ClassicReads is > 0 and <= 161, "per-route read budget");
            Console.WriteLine("Synthetic checks complete. 10 reconnects, 10 resumes, 21 leases closed.");
        }
        finally { Console.CancelKeyPress -= Cancel; }
    }
}
