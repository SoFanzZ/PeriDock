using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class AdaptiveMonitoringTests
{
    private static Cell Component(string part, BatteryPosition position, int percent, DateTimeOffset at,
        ChargeState charge = ChargeState.Discharging) =>
        new(part, percent, null, Origin.Gatt, at, at, charge, Position: position);

    private static Observation Status(string part, DateTimeOffset at, ChargeState charge) =>
        new(LinkState.Online, []) { Status = new(part, at, charge, PowerSource.External) };

    [Theory]
    [InlineData(BatteryPosition.Left, true)]
    [InlineData(BatteryPosition.Right, true)]
    [InlineData(BatteryPosition.Case, true)]
    [InlineData(BatteryPosition.Left, false)]
    [InlineData(BatteryPosition.Right, false)]
    [InlineData(BatteryPosition.Case, false)]
    public async Task ReturningPartKeepsOwnPowerAndTimestampRegardlessOfSiblingDelay(BatteryPosition position, bool during)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        string part = position.ToString();
        Cell Other() => clock.Cell(61, "other", source: Origin.Gatt);
        adapter.OverrideRead = new(LinkState.Online, [Other()], IsSnapshot: true)
            { Absent = [new(part, clock.GetUtcNow())] };
        await monitor.RefreshAsync();
        clock.Advance();
        var sampled = clock.GetUtcNow();
        var charging = Status(part, sampled.AddMilliseconds(50), ChargeState.Charging);
        adapter.DuringRead = () =>
        {
            clock.AdvanceSeconds(1);
            if (during) adapter.Push!(charging);
            adapter.OverrideRead = new(LinkState.Online,
                [Component(part, position, 13, sampled), Other()], IsSnapshot: true);
        };
        await monitor.RefreshAsync(true);
        if (!during) adapter.Push!(charging);
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Empty(sink.Sent);
        Assert.Equal(13, card.Percent);
        Assert.Equal(sampled, card.ConfirmedBattery!.SampledAt);
        Assert.Equal(position, card.ConfirmedBattery.Position);
        Assert.Equal(ChargeState.Charging, card.ConfirmedBattery.Charge);
        Assert.Equal(ChargeState.Discharging, card.Active.Last.Single(c => c.Value.Part == part).Value.Charge);
        clock.Advance(10);
        Assert.DoesNotContain(Assert.Single(monitor.Snapshot()).Active.Current, c => c.Value.Part == part);
    }

    [Theory]
    [InlineData(-10, false)]
    [InlineData(0, false)]
    [InlineData(50, true)]
    [InlineData(100, true)]
    public async Task ExplicitAbsenceFencesOnlyThroughItsOwnTimestamp(int milliseconds, bool returns)
    {
        foreach (bool during in new[] { true, false })
        {
            var clock = new Clock();
            var adapter = new Notifying(clock);
            var sink = new Notifications();
            await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
            await monitor.RefreshAsync();
            clock.Advance();
            var at = clock.GetUtcNow();
            void Push() => adapter.Push!(Observation.Report(
                Component("L", BatteryPosition.Left, 14, at.AddMilliseconds(milliseconds)) with { ReadAt = clock.GetUtcNow() }));
            adapter.DuringRead = () =>
            {
                clock.AdvanceSeconds(1);
                if (during) Push();
                adapter.OverrideRead = new(LinkState.Online, [clock.Cell(61, "R", source: Origin.Gatt)], IsSnapshot: true)
                    { Absent = [new("L", at)] };
            };
            await monitor.RefreshAsync(true);
            if (!during) Push();
            var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
            Assert.Equal(returns ? 14 : 61, card.Percent);
            Assert.Equal(returns ? 1 : 0, sink.Sent.Count);
            // A subsequent full inventory that omits the part must still retire it.
            clock.Advance();
            adapter.DuringRead = null;
            adapter.OverrideRead = new(LinkState.Online, [clock.Cell(60, "R", source: Origin.Gatt)], IsSnapshot: true);
            await monitor.RefreshAsync(true);
            Push();
            Assert.Equal(60, Assert.Single(monitor.Snapshot()).Percent);
        }
    }

    [Theory]
    [InlineData("L", ChargeState.Charging, 1, true)]
    [InlineData("L", ChargeState.Full, 1, true)]
    [InlineData("L", ChargeState.Charging, 0, false)]
    [InlineData("L", ChargeState.Charging, -1, false)]
    [InlineData("L", ChargeState.Unknown, 1, false)]
    [InlineData("R", ChargeState.Charging, 1, false)]
    public async Task FreshChargeCanEndQuietBetweenRendersWithoutRefreshingTheGauge(
        string part, ChargeState charge, int offset, bool resumed)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var first = clock.GetUtcNow();
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 22, first));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        var muted = clock.GetUtcNow();
        clock.AdvanceSeconds(2);
        adapter.Push!(Status(part, muted.AddSeconds(offset), charge));
        Assert.Equal(first, Assert.Single(monitor.Snapshot()).Active.LastSuccess);
        Assert.Equal(resumed, monitor.Settings.For(Peer.Id).QuietDischarge == null);
        clock.Advance();
        adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 19, clock.GetUtcNow())));
        monitor.ReviewReminders(sink);
        Assert.Equal(resumed ? 1 : 0, sink.Sent.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChargingWhileAPollIsInFlightEndsQuietWithoutOverridingItsNewerDischarge(bool pushed)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        Observation Level(int value) => new(LinkState.Online,
            [Component("L", BatteryPosition.Left, value, clock.GetUtcNow())], IsSnapshot: true);
        adapter.OverrideRead = Level(21);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        clock.Advance();
        adapter.DuringRead = () =>
        {
            var early = Level(21);
            clock.AdvanceSeconds(1);
            adapter.Push!(Status("L", clock.GetUtcNow(), ChargeState.Charging));
            clock.AdvanceSeconds(1);
            if (pushed) adapter.Push!(Level(19) with { IsSnapshot = false });
            adapter.OverrideRead = pushed ? early : Level(19);
        };
        await monitor.RefreshAsync(true);
        var sink = new Notifications();
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(19, card.Percent);
        Assert.Equal(ChargeState.Discharging, card.ConfirmedBattery!.Charge);
        Assert.Null(card.Options.QuietDischarge);
        Assert.Single(sink.Sent);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("withdrawn")]
    [InlineData("disconnect")]
    [InlineData("older")]
    [InlineData("stale")]
    public async Task ChargingWhileAPollIsInFlightRequiresContinuousLiveEvidence(string result)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        var original = clock.GetUtcNow();
        adapter.OverrideRead = Observation.Report(Component("L", BatteryPosition.Left, 21, original));
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        clock.Advance(result == "stale" ? 12 : 1);
        adapter.DuringRead = () =>
        {
            clock.AdvanceSeconds(1);
            var at = clock.GetUtcNow();
            if (result == "withdrawn")
                adapter.Push!(new(LinkState.Online, []) { Absent = [new("L", at)] });
            adapter.Push!(Status("L", result == "older" ? original : at, ChargeState.Charging));
            clock.AdvanceSeconds(1);
            adapter.OverrideRead = result switch
            {
                "disconnect" => Observation.Fault(Failure.Disconnected, LinkState.Offline),
                "absent" => new(LinkState.Online, [], IsSnapshot: true) { Absent = [new("L", at)] },
                _ => new(LinkState.Online, [Component("L", BatteryPosition.Left, 19, clock.GetUtcNow())], IsSnapshot: true)
            };
        };
        await monitor.RefreshAsync(true);
        Assert.NotNull(monitor.Settings.For(Peer.Id).QuietDischarge);
        var sink = new Notifications();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public async Task ACompleteChargingSampleCannotBeLostBetweenTwoDischargingRenders()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        Observation Sample(int percent, ChargeState charge) =>
            Observation.Report(Component("L", BatteryPosition.Left, percent, clock.GetUtcNow(), charge));
        adapter.OverrideRead = Sample(19, ChargeState.Discharging);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        clock.Advance();
        var writes = new List<Preferences>();
        monitor.SaveRequested += writes.Add;
        adapter.Push!(Sample(19, ChargeState.Charging));
        Assert.Null(Assert.Single(writes).For(Peer.Id).QuietDischarge);
        clock.Advance();
        adapter.Push!(Sample(18, ChargeState.Discharging));
        var sink = new Notifications();
        monitor.ReviewReminders(sink);
        Assert.Single(sink.Sent);
    }

    [Fact]
    public async Task EachMutedComponentMustRecoverAndEachPendingEarIsExplained()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        Observation Both() => Observation.Report(Component("L", BatteryPosition.Left, 6, clock.GetUtcNow()),
            Component("R", BatteryPosition.Right, 9, clock.GetUtcNow()));
        adapter.OverrideRead = Both();
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Peer.Id, true));
        clock.Advance();
        adapter.Push!(Status("L", clock.GetUtcNow(), ChargeState.Charging));
        Assert.NotNull(monitor.Settings.For(Peer.Id).QuietDischarge);
        adapter.Push!(Status("R", clock.GetUtcNow(), ChargeState.Charging));
        Assert.Null(monitor.Settings.For(Peer.Id).QuietDischarge);
        clock.Advance();
        adapter.Push!(Both());
        var sink = new SingleBalloon();
        Assert.Equal("L", Assert.Single(monitor.Snapshot()).NoticeBattery?.Part);
        var afterFirst = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal("L", sink.Part);
        Assert.Equal("R", afterFirst.NoticeBattery?.Part);
        Assert.Equal(AlertSeverity.None, afterFirst.LastNotice);
        sink.Part = null;
        var afterSecond = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal("R", sink.Part);
        Assert.Equal(AlertSeverity.Critical, afterSecond.LastNotice);
    }

    private sealed class SingleBalloon : INotifications
    {
        public string? Part { get; set; }
        public bool MayInterrupt => Part == null;
        public bool TryNotify(Alert alert)
        {
            if (!MayInterrupt) return false;
            Part = alert.Part;
            return true;
        }
    }
}
