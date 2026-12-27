using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class AdaptiveMonitoringTests
{
    [Fact]
    public async Task ConfirmedDischargingLevelIsNotLostToARepeatedStatus()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 13, clock.GetUtcNow(), ChargeState.Charging));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 16, clock.GetUtcNow()));
        clock.AdvanceSeconds(1);
        adapter.DuringRead = () => adapter.Push!(new Observation(LinkState.Online, [])
            { Status = new("L", clock.GetUtcNow(), ChargeState.Discharging, PowerSource.Battery) });
        await monitor.RefreshAsync(force: true);
        var sink = new Notifications();
        var confirmed = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(16, confirmed.Percent);
        Assert.Equal(16, Assert.Single(sink.Sent).Percent);
        Assert.False(monitor.HasDueReads());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostChargeReadIsOneShotAndCanRecoverAtTheSamePercentage(bool duringRead)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var at = clock.GetUtcNow();
        var starting = Component("L", BatteryPosition.Left, 17, at, ChargeState.Charging);
        adapter.OverrideRead = Observation.Report(starting);
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        var delayed = Component("L", BatteryPosition.Left, 19, clock.GetUtcNow(), ChargeState.Charging);
        void EndCharge() => adapter.Push!(new Observation(LinkState.Online, [])
            { Status = new("L", clock.GetUtcNow(), ChargeState.Discharging, PowerSource.Battery) });
        clock.AdvanceSeconds(1);
        if (duringRead)
        {
            adapter.DuringRead = EndCharge;
            adapter.OverrideRead = Observation.Report(delayed);
            await monitor.RefreshAsync(force: true);
            adapter.DuringRead = null;
        }
        else EndCharge();
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(delayed));
        Assert.True(monitor.HasDueReads());
        Assert.Null(Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        var reads = adapter.Reads;
        adapter.OverrideRead = Observation.Report(delayed);
        await monitor.RefreshAsync();
        Assert.Equal(reads + 1, adapter.Reads);
        for (int i = 0; i < 12; i++)
        {
            clock.AdvanceSeconds(1);
            EndCharge();
            Assert.False(monitor.HasDueReads());
            Assert.Null(Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        }
        Assert.Empty(sink.Sent);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 17, clock.GetUtcNow())));
        Assert.Equal(17, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Equal(17, Assert.Single(sink.Sent).Percent);
        Assert.False(monitor.HasDueReads());
    }

    [Theory]
    [InlineData(true, 8)]
    [InlineData(true, 63)]
    [InlineData(false, 8)]
    [InlineData(false, 63)]
    public async Task UnpluggingWithNoGaugeCannotSendALowBeforeTheNextMeasurement(bool separatePower, int next)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var first = clock.GetUtcNow();
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 7, first,
            separatePower ? ChargeState.Discharging : ChargeState.Charging));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        if (separatePower) adapter.Push!(Status("L", clock.GetUtcNow(), ChargeState.Charging));
        clock.AdvanceSeconds(1);
        adapter.Push!(new Observation(LinkState.Online, [])
            { Status = new("L", clock.GetUtcNow(), ChargeState.Discharging, PowerSource.Battery) });
        var awaiting = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Empty(sink.Sent);
        Assert.Empty(monitor.Settings.Alerts);
        Assert.Equal(first, awaiting.Active.LastSuccess);
        Assert.True(awaiting.Active.WaitingAfterCharge);
        Assert.Empty(awaiting.Active.Current);
        Assert.Null(awaiting.Percent);
        Assert.Empty(TaskbarDevices.ForGlance([awaiting], false));
        Assert.True(monitor.HasDueReads());

        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("R", BatteryPosition.Right, 15, clock.GetUtcNow())));
        var other = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(15, other.Percent);
        Assert.Equal(15, Assert.Single(TaskbarDevices.ForGlance([other], false)).Percent);
        Assert.True(monitor.HasDueReads());
        Assert.Equal("R", Assert.Single(sink.Sent).Part);
        Assert.Equal("R", other.NoticeBattery?.Part);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, next, clock.GetUtcNow())));
        var fresh = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.False(monitor.HasDueReads());
        Assert.False(fresh.Active.Current.Single(s => s.Value.Part == "L").AwaitingDischargeSample);
        Assert.Equal(next == 8 ? 2 : 1, sink.Sent.Count);
        if (next == 8) Assert.Equal(("L", next, AlertSeverity.Critical), (sink.Sent[1].Part, sink.Sent[1].Percent, sink.Sent[1].Severity));
    }

    [Theory]
    [InlineData(BatteryPosition.Left, false)]
    [InlineData(BatteryPosition.Left, true)]
    [InlineData(BatteryPosition.Unspecified, false)]
    [InlineData(BatteryPosition.Main, false)]
    public async Task ReturningSiblingCannotExtendOrEndTheOriginalDischargeQuiet(BatteryPosition position, bool withCase)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        Cell Original(int value, ChargeState state) =>
            Component(position == BatteryPosition.Main ? "battery-1" : "L", position, value, clock.GetUtcNow(), state);
        Cell Case() => Component("box", BatteryPosition.Case, 100, clock.GetUtcNow(), ChargeState.Full);
        var left = Original(18, ChargeState.Discharging);
        adapter.OverrideRead = new(LinkState.Online, withCase ? [left, Case()] : [left], IsSnapshot: true);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        clock.Advance();
        adapter.Push!(Observation.Report(Component("R", BatteryPosition.Right, 98, clock.GetUtcNow(), ChargeState.Charging)));
        Assert.NotNull(monitor.Settings.For(Peer.Id).QuietDischarge);
        clock.Advance();
        adapter.OverrideRead = new(LinkState.Online, [Original(19, ChargeState.Charging),
            Component("R", BatteryPosition.Right, 5, clock.GetUtcNow())], IsSnapshot: true);
        await monitor.RefreshAsync(true);
        Assert.Null(monitor.Settings.For(Peer.Id).QuietDischarge);
        clock.Advance();
        adapter.OverrideRead = new(LinkState.Online, [Original(9, ChargeState.Discharging)], IsSnapshot: true);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(AlertSeverity.Critical, Assert.Single(sink.Sent).Severity);
    }

    [Fact]
    public async Task ReplacedAggregateDoesNotResumeQuietForAnUnrelatedComponent()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        adapter.OverrideRead = Observation.Report(clock.Cell(18, source: Origin.Gatt));
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        clock.Advance();
        adapter.Push!(Observation.Report(clock.Cell(100, Cell.Main, ChargeState.Full, Origin.Gatt),
            Component("box", BatteryPosition.Case, 98, clock.GetUtcNow(), ChargeState.Charging)));
        Assert.NotNull(monitor.Settings.For(Peer.Id).QuietDischarge);
        Assert.Equal("box", Assert.Single(monitor.Snapshot()).ConfirmedBattery!.Part);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CrossingSurvivesACombinedRenderOrPoll(bool polling, bool low)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        monitor.Configure(Peer.Id, new(ChargeTarget: 80));
        Observation Level(int value, ChargeState charge) =>
            Observation.Report(Component("L", BatteryPosition.Left, value, clock.GetUtcNow(), charge));
        adapter.OverrideRead = Level(low ? 19 : 79, ChargeState.Discharging) with { IsSnapshot = true };
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        Assert.Equal(low ? 1 : 0, sink.Sent.Count);
        void Burst()
        {
            clock.AdvanceSeconds(1);
            adapter.Push!(Level(low ? 25 : 79, ChargeState.Charging));
            clock.AdvanceSeconds(1);
            adapter.Push!(Level(low ? 20 : 80, low ? ChargeState.Discharging : ChargeState.Charging));
        }
        if (polling)
        {
            adapter.DuringRead = Burst;
            await monitor.RefreshAsync(true);
        }
        else Burst();
        Assert.Equal(low ? 1 : 0, sink.Sent.Count);
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        monitor.ReviewReminders(sink);
        Assert.False(card.Active.ChargeStartedAtTarget);
        Assert.Equal(low ? 2 : 1, sink.Sent.Count);
        Assert.Equal(low ? AlertSeverity.Low : AlertSeverity.Target, sink.Sent[^1].Severity);
    }

    [Theory]
    [InlineData("removed")]
    [InlineData("discharged")]
    [InlineData("muted")]
    [InlineData("expired")]
    [InlineData("reconnected")]
    [InlineData("target-edited")]
    public async Task CrossingCannotDeliverAfterLosingItsEvidence(string interruption)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        monitor.Configure(Peer.Id, new(ChargeTarget: 80));
        Observation Level(int value, ChargeState charge) =>
            Observation.Report(Component("L", BatteryPosition.Left, value, clock.GetUtcNow(), charge));
        adapter.OverrideRead = Level(79, ChargeState.Charging);
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        adapter.Push!(Level(80, ChargeState.Charging));
        clock.AdvanceSeconds(1);
        switch (interruption)
        {
            case "removed": adapter.Push!(new(LinkState.Online, []) { Absent = [new("L", clock.GetUtcNow())] }); break;
            case "discharged": adapter.Push!(Level(80, ChargeState.Discharging)); break;
            case "muted": monitor.Configure(Peer.Id, new(ChargeTarget: 80, Muted: true)); break;
            case "expired": clock.Advance(11); break;
            case "reconnected":
                monitor.Suspend();
                adapter.OverrideRead = Level(80, ChargeState.Charging);
                await monitor.ResumeAsync();
                break;
            case "target-edited": monitor.Configure(Peer.Id, new(ChargeTarget: 90)); break;
        }
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PowerOnlyTransitionInterruptsOnlyTheCorrespondingDischarge(bool betweenRenders, bool duringPoll)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var history = new BatteryHistory(null, clock.GetUtcNow(), clock: clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new() { HistoryEnabled = true }, clock);
        Observation Both(int value) => new(LinkState.Online,
            [Component("L", BatteryPosition.Left, value, clock.GetUtcNow()),
                Component("R", BatteryPosition.Right, value, clock.GetUtcNow())], IsSnapshot: true);
        void Observe() => history.Observe(monitor.Snapshot(), clock.GetUtcNow());
        IReadOnlyList<HistoryPoint> Points(string part) => history.For(Peer.Id, part, DateTimeOffset.UnixEpoch);
        HistoryAnalysis Analyze(string part) => BatteryHistory.Analyze(Points(part),
            monitor.Snapshot().Single().Active.Current.Single(x => x.Value.Part == part).Value, clock.GetUtcNow());
        adapter.OverrideRead = Both(99);
        await monitor.RefreshAsync();
        Observe();
        for (int i = 1; i <= 12; i++)
        {
            clock.Advance(10);
            adapter.Push!(Both(99 - i));
            Observe();
        }
        Assert.NotNull(Analyze("L").Remaining);
        var before = Points("L").ToArray();
        void Charge()
        {
            clock.Advance();
            adapter.Push!(Status("L", clock.GetUtcNow(), ChargeState.Charging));
        }
        if (duringPoll)
        {
            adapter.DuringRead = () =>
            {
                Charge();
                clock.Advance(9);
                if (betweenRenders) adapter.Push!(Both(87) with { IsSnapshot = false });
                adapter.OverrideRead = Both(87);
            };
            await monitor.RefreshAsync(true);
        }
        else
        {
            Charge();
            if (!betweenRenders)
            {
                Observe();
                Assert.Equal(before, Points("L"));
                Assert.Null(Analyze("L").Remaining);
            }
            clock.Advance(9);
            adapter.Push!(Both(87));
        }
        Observe();
        Assert.True(Points("L")[^1].BreakBefore);
        Assert.Null(Analyze("L").Remaining);
        Assert.False(Points("R")[^1].BreakBefore);
        Assert.NotNull(Analyze("R").Remaining);
    }
}
