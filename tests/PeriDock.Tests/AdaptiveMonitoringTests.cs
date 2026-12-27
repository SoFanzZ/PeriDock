using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class AdaptiveMonitoringTests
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
        public bool? FullCoverage { get; init; }
        public bool OneInitialValue { get; init; }
        public bool OmitLeft { get; set; }
        public Observation? OverrideRead { get; set; }
        public string Protocol => "test";
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) => Capability.Notifications | Capability.MultipleCells;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Reads++;
            var result = Observation.Report(time.Cell(60 - Reads, "L", source: Origin.Gatt),
                time.Cell(65, "R", source: Origin.Gatt)) with { IsSnapshot = true };
            if (OmitLeft || OneInitialValue && Reads == 1) result = result with { Cells = [result.Cells[1]] };
            DuringRead?.Invoke();
            return Task.FromResult(OverrideRead ?? result);
        }
        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update, CancellationToken cancellationToken)
        {
            Attempts++;
            if (Failure != Failure.None) throw new DeviceException(Failure);
            Push = update;
            return ValueTask.FromResult<IAsyncDisposable?>(FullCoverage.HasValue
                ? new CoveredLease(FullCoverage.Value, () => Closed++) : new CloseLease(() => Closed++));
        }
        private sealed class CoveredLease(bool full, Action close) : IBatteryLevelSubscription
        {
            public bool MultipleBatteries => true;
            public bool CoversAllLevels => full;
            public ValueTask DisposeAsync() { close(); return ValueTask.CompletedTask; }
        }
        private sealed class CloseLease(Action close) : IAsyncDisposable
        {
            public ValueTask DisposeAsync() { close(); return ValueTask.CompletedTask; }
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 8)]
    public async Task AdvertisedButInitiallyMissingSiblingGetsPeriodicReads(bool complete, int interval)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock) { FullCoverage = complete, OneInitialValue = true };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.Single(Assert.Single(monitor.Snapshot()).Active.Current);
        for (int minute = 1; minute <= interval; minute++)
        {
            clock.Advance(1);
            adapter.Push!(Observation.Report(clock.Cell(65 - minute, "R", source: Origin.Gatt)));
            Assert.Equal(minute == interval, monitor.HasDueReads());
        }
        await monitor.RefreshAsync();
        Assert.Equal(2, adapter.Reads);
        Assert.Equal(1, adapter.Attempts);
        Assert.Equal(2, Assert.Single(monitor.Snapshot()).Active.Current.Count);
        Assert.False(monitor.HasDueReads());
    }

    [Theory]
    [InlineData(true, -4)]
    [InlineData(false, -4)]
    [InlineData(true, 40)]
    [InlineData(false, 40)]
    public async Task LateCallbacksCannotCancelAConcurrentReadOfTheSameEar(bool removal, int offset)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        var past = clock.GetUtcNow().AddSeconds(offset);
        clock.Advance(1);
        adapter.DuringRead = () => adapter.Push!(removal
            ? new Observation(LinkState.Online, []) { Absent = [new("L", past)] }
            : Observation.Report(clock.Cell(1, "L", source: Origin.Gatt) with { SampledAt = past }));
        await monitor.RefreshAsync(force: true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(58, card.Active.Current.Single(c => c.Value.Part == "L").Value.Percent);
        Assert.Equal(2, card.Active.Current.Count);
    }

    [Fact]
    public async Task DelayedWithdrawalStillBlocksAConcurrentWindowsFallback()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        clock.Advance();
        var removedAt = clock.GetUtcNow();
        clock.Advance();
        adapter.DuringRead = () => adapter.Push!(new Observation(LinkState.Online, [])
            { Absent = [new("L", removedAt)] });
        adapter.OverrideRead = Observation.Report(clock.Cell(99, source: Origin.Windows));
        await monitor.RefreshAsync(force: true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal("R", Assert.Single(card.Active.Current).Value.Part);
        Assert.Equal(65, card.Percent);
        Assert.Equal(2, adapter.Reads);
    }

    [Fact]
    public async Task CompleteReadRetiresMissingEarEvenIfTheOtherEarUpdatesDuringTheRead()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        clock.Advance();
        adapter.OmitLeft = true;
        adapter.DuringRead = () => adapter.Push!(Observation.Report(clock.Cell(41, "R", source: Origin.Gatt)));
        await monitor.RefreshAsync(force: true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(41, Assert.Single(card.Active.Current).Value.Percent);
        Assert.Equal(2, card.Active.Last.Count);
        Assert.Equal(2, adapter.Reads);
    }

    [Fact]
    public async Task ConcurrentFinalWithdrawalAndMissingSiblingClearTheLastVisibleLevel()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        clock.Advance();
        adapter.OmitLeft = true;
        adapter.DuringRead = () => adapter.Push!(new Observation(LinkState.Online, [])
            { Absent = [new("R", clock.GetUtcNow())] });
        await monitor.RefreshAsync(force: true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Empty(card.Active.Current);
        Assert.Null(card.Percent);
        Assert.Equal(Failure.Unavailable, card.Active.Error);
    }

    [Fact]
    public async Task LateLowNotificationCannotBringBackAPartOmittedByTheLastRead()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        clock.Advance();
        var delayed = clock.GetUtcNow();
        clock.Advance();
        adapter.OmitLeft = true;
        await monitor.RefreshAsync(force: true);
        Assert.Equal(65, Assert.Single(monitor.Snapshot()).Percent);
        clock.AdvanceSeconds(2);
        adapter.Push!(Observation.Report(clock.Cell(3, "L", source: Origin.Gatt) with { SampledAt = delayed }));
        var card = Assert.Single(monitor.Snapshot());
        Assert.Null(card.NoticeBattery);
        Assert.Equal(65, Assert.Single(card.Active.Current).Value.Percent);
        adapter.Push!(Observation.Report(clock.Cell(45, "L", source: Origin.Gatt)));
        Assert.Equal(45, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(2, adapter.Reads);
    }

    [Theory]
    [InlineData("disconnect", null, 0)]
    [InlineData("absence", null, 0)]
    [InlineData("absence-tie", null, 0)]
    [InlineData("newer", 48, 0)]
    [InlineData("charge", 12, 0)]
    [InlineData("older", 12, 1)]
    public async Task PollResolvesConcurrentLevelBySessionPartAndSampleTime(string result, int? percent, int expected)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        var push = adapter.Push!;
        clock.Advance();
        int provisionalNotices = -1;
        adapter.DuringRead = () =>
        {
            var previous = clock.Cell(44, "L", source: Origin.Gatt);
            clock.AdvanceSeconds(1);
            push(Observation.Report(clock.Cell(12, "L", result == "charge" ? ChargeState.Unknown :
                ChargeState.Discharging, Origin.Gatt)));
            monitor.ReviewReminders(sink);
            provisionalNotices = sink.Sent.Count;
            if (result != "absence-tie") clock.AdvanceSeconds(1);
            adapter.OverrideRead = result switch
            {
                "disconnect" => Observation.Fault(Failure.Disconnected, LinkState.Offline),
                "absence" or "absence-tie" => new Observation(LinkState.Online, [], IsSnapshot: true)
                    { Absent = [new("L", clock.GetUtcNow())] },
                "older" => new(LinkState.Online, [previous], IsSnapshot: true),
                "charge" => new(LinkState.Online, [clock.Cell(12, "L", ChargeState.Charging, Origin.Gatt)], IsSnapshot: true),
                _ => new(LinkState.Online, [clock.Cell(48, "L", source: Origin.Gatt)], IsSnapshot: true)
            };
        };
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(0, provisionalNotices);
        Assert.Equal(percent, card.Percent);
        Assert.Equal(expected, sink.Sent.Count);
        if (result == "charge") Assert.Equal(ChargeState.Charging, card.ConfirmedBattery?.Charge);
        if (result != "disconnect") return;
        Assert.Equal(LinkState.Offline, card.Active.State);
        adapter.DuringRead = null;
        adapter.OverrideRead = null;
        clock.Advance();
        await monitor.RefreshAsync(true);
        Assert.Equal(2, adapter.Attempts);
        Assert.Equal(1, adapter.Closed);
        push(Observation.Report(clock.Cell(2, "L", source: Origin.Gatt)));
        Assert.Equal(57, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task SensorTimeBeatsDeliveryOrderWhileWaitingForTheOtherEar()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        clock.Advance();
        adapter.DuringRead = () =>
        {
            var sampled = clock.GetUtcNow();
            clock.AdvanceSeconds(1);
            var left = clock.Cell(62, "L", source: Origin.Gatt);
            clock.AdvanceSeconds(1);
            adapter.Push!(Observation.Report(clock.Cell(6, "L", source: Origin.Gatt) with { SampledAt = sampled }));
            clock.AdvanceSeconds(1);
            adapter.OverrideRead = new(LinkState.Online, [left, clock.Cell(72, "R", source: Origin.Gatt)], IsSnapshot: true);
        };
        await monitor.RefreshAsync(true);
        var sink = new Notifications();
        Assert.Equal(62, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public async Task LevelOnlyPushCannotLoseAnArmedChargeCrossingOrInferANewChargeState()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        monitor.Configure(Peer.Id, new(ChargeTarget: 80));
        adapter.OverrideRead = Observation.Report(clock.Cell(76, charge: ChargeState.Charging, source: Origin.Gatt));
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        clock.Advance();
        adapter.Push!(Observation.Report(clock.Cell(79, charge: ChargeState.Unknown, source: Origin.Gatt)));
        Assert.Equal(ChargeState.Unknown, Assert.Single(monitor.ReviewReminders(sink).Cards).ConfirmedBattery?.Charge);
        Assert.Empty(sink.Sent);
        clock.Advance();
        adapter.OverrideRead = Observation.Report(clock.Cell(81, charge: ChargeState.Charging, source: Origin.Gatt));
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        monitor.ReviewReminders(sink);
        Assert.Equal(AlertSeverity.Target, Assert.Single(sink.Sent).Severity);
    }

    [Fact]
    public async Task PowerChangeDoesNotRefreshTheGaugePersistItOrPostponeThePoll()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications { MayInterrupt = false };
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var measured = clock.GetUtcNow();
        adapter.OverrideRead = Observation.Report(clock.Cell(13, charge: ChargeState.Discharging, source: Origin.Gatt));
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        int saves = 0;
        monitor.SaveRequested += _ => saves++;
        clock.Advance(4);
        var now = clock.GetUtcNow();
        adapter.Push!(BatteryServiceCodec.StatusNotification([0, 0x29, 0], Cell.Main, now, now)!);
        adapter.Push!(BatteryServiceCodec.StatusNotification([0, 0x41, 0], Cell.Main, now.AddSeconds(-1), now)!);
        sink.MayInterrupt = true;
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(13, card.Percent);
        Assert.Equal(ChargeState.Charging, card.ConfirmedBattery?.Charge);
        Assert.Equal(measured, card.ConfirmedBattery?.SampledAt);
        Assert.Equal(measured, card.Active.LastSuccess);
        Assert.Empty(sink.Sent);
        Assert.Equal(0, saves);
        clock.Advance(4);
        Assert.True(monitor.HasDueReads());
        clock.Advance(3);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWithdrawalOrDischargeBetweenReviewsEndsOnlyTheAffectedCycle(bool removal)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        monitor.Configure(Peer.Id, new(ChargeTarget: 80));
        Cell Charging(string part, int value) => clock.Cell(value, part, ChargeState.Charging, Origin.Gatt);
        adapter.OverrideRead = Observation.Report(Charging("L", 76), Charging("R", 77));
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        clock.Advance();
        var now = clock.GetUtcNow();
        adapter.Push!(BatteryServiceCodec.StatusNotification(removal ? [0, 0, 0] : [0, 0x41, 0], "L", now, now)!);
        clock.Advance();
        adapter.Push!(Observation.Report(Charging("L", 84), Charging("R", 85)));
        monitor.ReviewReminders(sink);
        Assert.Equal("R", Assert.Single(sink.Sent).Part);
    }

    [Fact]
    public async Task RemovalDuringReadRetiresOnlyThatPartAndRejectsTheOlderSnapshot()
    {
        var time = new Clock();
        var adapter = new Notifying(time);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), time);
        await monitor.RefreshAsync();
        time.Advance(2);
        var absent = new Observation(LinkState.Online, []) { Absent = [new("R", time.GetUtcNow())] };
        adapter.DuringRead = () => adapter.Push!(absent);
        await monitor.RefreshAsync(force: true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(58, Assert.Single(card.Active.Current).Value.Percent);
        Assert.Equal(2, card.Active.Last.Count);
        Assert.Equal(2, adapter.Reads);
        time.AdvanceSeconds(3);
        adapter.Push!(Observation.Report(time.Cell(1, "R", source: Origin.Gatt) with
        {
            SampledAt = absent.Absent[0].ObservedAt.AddSeconds(-1)
        }));
        Assert.Equal(58, Assert.Single(monitor.Snapshot()).Percent);
        adapter.Push!(Observation.Report(time.Cell(39, "R", source: Origin.Gatt)));
        Assert.Equal(39, Assert.Single(monitor.Snapshot()).Percent);
        adapter.Push!(absent);
        Assert.Equal(39, Assert.Single(monitor.Snapshot()).Percent);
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
