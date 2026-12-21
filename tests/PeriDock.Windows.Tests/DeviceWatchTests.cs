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
