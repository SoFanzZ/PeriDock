using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;
using Windows.Devices.Enumeration;

namespace PeriDock.Windows.Tests;

public sealed class DeviceWatchTests
{
    private sealed class Clock : TimeProvider
    {
        private long ticks;
        public override long GetTimestamp() => ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public void Advance(int seconds) => ticks += TimeSpan.FromSeconds(seconds).Ticks;
    }

    private sealed class Watch : IDeviceWatch
    {
        public DeviceWatcherStatus State { get; set; } = DeviceWatcherStatus.EnumerationCompleted;
        public bool FailStatus { get; set; }
        public bool FailStart { get; init; }
        public bool FailClose { get; init; }
        public int Starts { get; private set; }
        public int Closes { get; private set; }
        public DeviceWatcherStatus Status => FailStatus ? throw new ObjectDisposedException("fake") : State;
        public void Start()
        {
            Starts++;
            if (FailStart) throw new InvalidOperationException("Synthetic subscription failure");
        }
        public void Dispose()
        {
            Closes++;
            if (FailClose) throw new InvalidOperationException("Synthetic detach failure");
        }
    }

    private static WindowsDiscovery Discovery(Clock clock, Dictionary<WatchSource, Watch> active) =>
        new(new(), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(3), clock,
            source => active[source] = new Watch { State = DeviceWatcherStatus.Started });

    [Fact]
    public async Task OnlyLiveConnectionUpdatesPrecedeTheExistingScan()
    {
        var active = new Dictionary<WatchSource, Watch>();
        await using var discovery = Discovery(new Clock(), active);
        var log = new List<string>();
        discovery.Changed += () => log.Add("scan");
        discovery.BluetoothConnected += key => log.Add(key);
        Assert.True(discovery.StartWatching());
        var old = active[WatchSource.Classic];
        discovery.StopWatching();
        Assert.True(discovery.StartWatching());
        discovery.OnWatchEvent(old, update: true, connectedKey: "old");
        foreach (var source in new[] { WatchSource.Classic, WatchSource.LowEnergy })
        {
            var sender = active[source];
            sender.State = DeviceWatcherStatus.EnumerationCompleted;
            discovery.OnWatchEvent(sender, update: false, connectedKey: "initial");
            discovery.OnWatchEvent(sender, update: true);
            discovery.OnWatchEvent(sender, update: true, connectedKey: "peer");
            Assert.Equal(["scan", "scan", "peer", "scan"], log);
            log.Clear();
        }
    }

    [Fact]
    public async Task EachSourceReconcilesAfterInitialAddsAndForwardsLiveChanges()
    {
        var active = new Dictionary<WatchSource, Watch>();
        await using var discovery = Discovery(new Clock(), active);
        var events = new List<string>();
        discovery.Changed += () => events.Add("scan");
        discovery.Removed += item => events.Add(item.Key);
        Assert.True(discovery.StartWatching());
        foreach (var source in new[] { WatchSource.Hid, WatchSource.LowEnergy, WatchSource.Classic })
        {
            var sender = active[source];
            events.Clear();
            // Paired devices from the initial enumeration must not cause a scan per entry.
            for (int i = 0; i < 10; i++) discovery.OnWatchEvent(sender, update: false);
            Assert.Empty(events);
            sender.State = DeviceWatcherStatus.EnumerationCompleted;
            discovery.OnWatchEvent(sender, update: false);
            Assert.Equal(["scan"], events);
            discovery.OnWatchEvent(sender, update: true, new DeviceRemoval("lost", source == WatchSource.Hid));
            discovery.OnWatchEvent(sender, update: true); // Connected again, no removal.
            discovery.OnWatchEvent(sender, update: false); // Live Added.
            Assert.Equal(["scan", "lost", "scan", "scan", "scan"], events);
        }
    }

    [Fact]
    public async Task OldDisconnectsCannotInvalidateAReconnectedDeviceAfterRetryOrResume()
    {
        var active = new Dictionary<WatchSource, Watch>();
        var clock = new Clock();
        await using var discovery = Discovery(clock, active);
        int scans = 0, removals = 0;
        discovery.Changed += () => scans++;
        discovery.Removed += _ => removals++;
        Assert.True(discovery.StartWatching());
        var old = active[WatchSource.LowEnergy];
        old.State = DeviceWatcherStatus.Aborted;
        Assert.False(discovery.MaintainWatchers());
        clock.Advance(30);
        Assert.True(discovery.MaintainWatchers());
        var current = active[WatchSource.LowEnergy];
        Assert.NotSame(old, current);
        // A callback that already read the old watcher's status crosses the restart.
        old.State = current.State = DeviceWatcherStatus.EnumerationCompleted;
        discovery.OnWatchEvent(old, update: true, new DeviceRemoval("radio"));
        discovery.OnWatchEvent(old, update: false);
        discovery.OnWatchEvent(current, update: false);
        Assert.Equal(1, scans);
        Assert.Equal(0, removals);

        discovery.StopWatching();
        discovery.OnWatchEvent(current, update: true, new DeviceRemoval("radio"));
        Assert.True(discovery.StartWatching());
        discovery.OnWatchEvent(current, update: true, new DeviceRemoval("radio"));
        var resumed = active[WatchSource.LowEnergy];
        // A genuine disconnect while the new watcher is still starting is urgent.
        discovery.OnWatchEvent(resumed, update: true, new DeviceRemoval("radio"));
        Assert.Equal(2, scans);
        Assert.Equal(1, removals);
        resumed.FailStatus = true;
        discovery.OnWatchEvent(resumed, update: true, new DeviceRemoval("radio"));
        Assert.Equal(2, scans);
        Assert.Equal(1, removals);
    }

    [Fact]
    public async Task RemovingAClosedTransportStillRescansUnlessMonitoringStopped()
    {
        var active = new Dictionary<WatchSource, Watch>();
        await using var discovery = Discovery(new Clock(), active);
        Assert.True(discovery.StartWatching());
        int scans = 0;
        discovery.Changed += () => scans++;
        discovery.Removed += lost =>
        {
            if (lost.Key == "suspend") discovery.StopWatching();
            throw new ObjectDisposedException("closed transport");
        };
        var sender = active[WatchSource.Hid];
        discovery.OnWatchEvent(sender, update: true, new DeviceRemoval("lost", true));
        Assert.Equal(1, scans);
        discovery.OnWatchEvent(sender, update: true, new DeviceRemoval("suspend", true));
        Assert.Equal(1, scans);
    }

    [Fact]
    public void FailedStartupIsReleasedAndRetriesAreIsolatedAndBounded()
    {
        var time = new Clock();
        var classic = new Watch();
        var hid = new Watch();
        var first = new Watch { FailStart = true, FailClose = true };
        var next = new Watch();
        int attempts = 0;
        using var group = new DeviceWatches(time, source => source switch
        {
            WatchSource.Classic => classic,
            WatchSource.Hid => hid,
            _ => ++attempts switch
            {
                1 => first,
                2 => throw new UnauthorizedAccessException(),
                _ => next
            }
        });
        Assert.False(group.Start());
        Assert.Equal(1, first.Closes);
        Assert.True(group.HidReady);
        Assert.Equal(new WatchReadiness(true, false, true), group.Readiness);
        time.Advance(29);
        Assert.False(group.Maintain());
        Assert.Equal(1, attempts);
        time.Advance(1);
        Assert.False(group.Maintain());
        Assert.Equal(2, attempts);
        time.Advance(59);
        Assert.False(group.Maintain());
        Assert.Equal(2, attempts);
        time.Advance(1);
        Assert.True(group.Maintain());
        Assert.True(group.Readiness.Complete);
        Assert.Equal(1, classic.Starts);
        Assert.Equal(1, hid.Starts);
        Assert.Equal(1, next.Starts);
        group.Stop();
        group.Stop();
        Assert.False(group.Maintain());
        Assert.False(group.HidReady);
        Assert.Equal(default, group.Readiness);
        Assert.Equal(1, classic.Closes);
        Assert.Equal(1, hid.Closes);
        Assert.Equal(1, next.Closes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LostWatcherBlocksPreviewImmediatelyAndCannotRestartWhileStopped(bool throwOnStatus)
    {
        var time = new Clock();
        var created = new List<Watch>();
        var group = new DeviceWatches(time, _ =>
        {
            var watch = new Watch();
            created.Add(watch);
            return watch;
        });
        Assert.True(group.Start());
        Assert.True(group.HidReady);
        created[^1].State = DeviceWatcherStatus.Aborted;
        created[^1].FailStatus = throwOnStatus;
        Assert.False(group.HidReady);
        Assert.False(group.Maintain());
        Assert.Equal(1, created[^1].Closes);
        time.Advance(30);
        Assert.True(group.Maintain());
        Assert.True(group.HidReady);
        Assert.Equal(4, created.Count);
        group.Stop();
        time.Advance(3600);
        Assert.False(group.Maintain());
        Assert.Equal(4, created.Count);
        Assert.True(group.Start());
        Assert.Equal(7, created.Count);
        group.Dispose();
        Assert.False(group.Start());
        Assert.All(created, watcher => Assert.Equal(1, watcher.Closes));
    }

    [Fact]
    public void InitialEnumerationHasATimeLimitAndNeverAuthorizesCommands()
    {
        var time = new Clock();
        var starting = new Watch { State = DeviceWatcherStatus.Started };
        int attempts = 0;
        using var group = new DeviceWatches(time, source =>
            source == WatchSource.Hid && ++attempts == 1 ? starting : new Watch());
        Assert.True(group.Start());
        Assert.False(group.HidReady);
        time.Advance(119);
        Assert.True(group.Maintain());
        time.Advance(1);
        Assert.False(group.Maintain());
        Assert.Equal(1, starting.Closes);
        time.Advance(30);
        Assert.True(group.Maintain());
        Assert.Equal(2, attempts);
        Assert.True(group.HidReady);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreviewQueryCannotOpenAnyPathBeforeHidEventsAreReady(bool marked)
    {
        await using var discovery = new WindowsDiscovery();
        var endpoint = new Endpoint(new("example", LinkKind.Cable), "LAMZU Maya X", DeviceKind.Mouse,
            LinkState.Unknown, Interfaces: [new("fake", 0x373e, 0x001c, 0, 2, 0xffff, 0, 0, 0, 65)],
            PreviewProtocol: marked);
        Assert.True(HidCatalog.Match(endpoint)!.RequiresPreview);
        var transport = new WindowsHid(discovery);
        var ex = await Assert.ThrowsAsync<DeviceException>(() => transport.QueryAsync(endpoint,
            StatusQuery.Battery, CancellationToken.None));
        Assert.Equal(Failure.PreviewDisabled, ex.Reason);
    }
}
