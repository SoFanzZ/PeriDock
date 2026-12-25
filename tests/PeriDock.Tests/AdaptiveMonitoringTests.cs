using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class AdaptiveMonitoringTests
{
    private static readonly Endpoint Peer = new(new("earbuds", LinkKind.BluetoothLE), "fixture",
        DeviceKind.Headset, LinkState.Online);

    private sealed class Notifying(Clock time) : IDeviceAdapter, IAsyncDisposable
    {
        public Failure Failure { get; set; }
        public int Reads { get; private set; }
        public int Attempts { get; private set; }
        public int Closed { get; private set; }
        public Action<Observation>? Push { get; private set; }
        public Action? DuringRead { get; set; }
        public string Protocol => "test";
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) => Capability.Notifications | Capability.MultipleCells;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Reads++;
            var result = Observation.Report(time.Cell(60 - Reads, "L"), time.Cell(65, "R")) with { IsSnapshot = true };
            DuringRead?.Invoke();
            return Task.FromResult(result);
        }
        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Failure != Failure.None) throw new DeviceException(Failure);
            Push = update;
            return ValueTask.FromResult<IAsyncDisposable?>(new CloseLease(() => Closed++));
        }
        private sealed class CloseLease(Action close) : IAsyncDisposable
        {
            public ValueTask DisposeAsync() { close(); return ValueTask.CompletedTask; }
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task SiblingNotificationsCannotStarveFullReadsAndWinOnlyTheirOwnRaces()
    {
        var time = new Clock();
        var adapter = new Notifying(time);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time);
        await monitor.RefreshAsync();
        adapter.DuringRead = () => adapter.Push!(Observation.Report(time.Cell(39, "R")));
        for (int i = 2; i <= 12; i += 2)
        {
            time.Advance(2);
            adapter.Push!(Observation.Report(time.Cell(41, "R")));
            Assert.Equal(i == 8, monitor.HasDueReads());
            if (monitor.HasDueReads()) await monitor.RefreshAsync();
            if (i == 8) Assert.Equal(39, Assert.Single(monitor.Snapshot()).Percent);
        }
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(58, card.Active.Current.Single(c => c.Value.Part == "L").Value.Percent);
        Assert.Equal(2, adapter.Reads);
        Assert.Equal(1, adapter.Attempts);
        monitor.Configure(card.Id, new(Paused: true));
        time.Advance(30);
        adapter.Push!(Observation.Report(time.Cell(8, "R")));
        Assert.False(monitor.HasDueReads());
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData(Failure.Timeout, 3)]
    [InlineData(Failure.Unavailable, 3)]
    [InlineData(Failure.Busy, 3)]
    [InlineData(Failure.AccessDenied, 1)]
    [InlineData(Failure.Unsupported, 1)]
    public async Task SubscriptionRetryIsBoundedAndUsesOrdinaryReads(Failure failure, int attempts)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock) { Failure = failure };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        for (int i = 0; i < 48; i++)
        {
            clock.Advance();
            if (monitor.HasDueReads()) await monitor.RefreshAsync();
        }
        Assert.Equal(attempts, adapter.Attempts);
        Assert.Equal(17, adapter.Reads);
        Assert.NotNull(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task TransientFailureRecoversOnceAndShutsDownCleanly()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock) { Failure = Failure.Busy };
        await using (var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock))
        {
            await monitor.RefreshAsync();
            adapter.Failure = Failure.None;
            clock.Advance(12);
            await monitor.RefreshAsync();
            Assert.NotNull(adapter.Push);
            await monitor.RefreshAsync(true);
            Assert.Equal(2, adapter.Attempts);
        }
        Assert.Equal(1, adapter.Closed);
    }

    [Fact]
    public async Task OfflinePausedAndUnsupportedChannelsNeedNoPeriodicRead()
    {
        var clock = new Clock();
        var inventory = new Inventory(Peer with { Connection = LinkState.Offline });
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Fault(Failure.Unsupported)));
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.False(monitor.HasDueReads());
        inventory.Items = [Peer];
        await monitor.RefreshAsync();
        clock.Advance(90);
        Assert.False(monitor.HasDueReads());
    }

    [Fact]
    public async Task ReminderStateRemainsAccurateWhenDeferredAndAfterDelivery()
    {
        var clock = new Clock();
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(13))));
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        var sink = new Notifications { MayInterrupt = false };
        LowNotice Review()
        {
            var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
            return Alerts.Explain(card.ConfirmedBattery!, card.Options, card.LastNotice, clock.GetUtcNow());
        }
        Assert.Equal(LowNotice.Pending, Review());
        sink.MayInterrupt = true;
        Assert.Equal(LowNotice.AlreadySent, Review());
        Assert.Single(sink.Sent);
        Assert.Equal(LowNotice.ChargeUnknown, Alerts.Explain(clock.Cell(4, charge: ChargeState.Unknown),
            new(), AlertSeverity.None, clock.GetUtcNow()));
    }
}
