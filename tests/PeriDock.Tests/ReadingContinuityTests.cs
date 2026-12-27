using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed partial class AdaptiveMonitoringTests
{
    [Theory]
    [InlineData(LinkKind.Cable, 52)]
    [InlineData(LinkKind.Usb, 8)]
    [InlineData(LinkKind.BluetoothLE, 52)]
    [InlineData(LinkKind.Bluetooth, 8)]
    public async Task WindowsChargeBitDoesNotConfirmAnUnchangedGauge(LinkKind link, int confirmed)
    {
        var clock = new Clock();
        var device = new Endpoint(new("power", link), "键盘", DeviceKind.Keyboard, LinkState.Online,
            SystemPercent: 7) { SystemCharging = true };
        var inventory = new Inventory(device);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(inventory,
            [new BluetoothAdapter(clock), new UsbPropertyAdapter(clock)], new(), clock);
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(7, first.Percent);
        clock.Advance(20);
        inventory.Items = [device with { SystemCharging = false }];
        await monitor.RefreshAsync();
        var waiting = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Empty(sink.Sent);
        Assert.True(waiting.Active.WaitingAfterCharge);
        Assert.Null(waiting.Percent);
        Assert.Equal(first.Active.LastSuccess, waiting.Active.LastSuccess);
        Assert.Empty(TaskbarDevices.ForGlance([waiting], false));
        Assert.True(monitor.HasDueReads());
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync();
        Assert.True(Assert.Single(monitor.ReviewReminders(sink).Cards).Active.WaitingAfterCharge);
        Assert.False(monitor.HasDueReads());
        Assert.Empty(sink.Sent);
        clock.AdvanceSeconds(4);
        inventory.Items = [device with { SystemCharging = false, SystemPercent = confirmed }];
        await monitor.RefreshAsync();
        var updated = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(confirmed, updated.Percent);
        Assert.False(updated.Active.WaitingAfterCharge);
        if (confirmed == 8) Assert.Equal(8, Assert.Single(sink.Sent).Percent);
        else Assert.Empty(sink.Sent);
    }

    [Fact]
    public void MissingWindowsPowerFlagCannotProveAChargeEndedOrRevalidateTheGauge()
    {
        var clock = new Clock();
        var samples = new Telemetry(time: clock);
        ChannelView Feed(ChargeState charge)
        {
            clock.AdvanceSeconds(1);
            samples.Apply(Observation.Report(clock.Cell(7, charge: charge, source: Origin.Windows)), clock.GetUtcNow());
            return samples.View(Peer, false, clock.GetUtcNow());
        }
        var first = Feed(ChargeState.Charging);
        var uncertain = Feed(ChargeState.Unknown);
        Assert.Equal(ChargeState.Unknown, Assert.Single(uncertain.Current).Value.Charge);
        Assert.False(uncertain.WaitingAfterCharge);
        Assert.True(Feed(ChargeState.NotCharging).WaitingAfterCharge);
        Assert.True(Feed(ChargeState.Unknown).WaitingAfterCharge);
        Assert.Equal(first.LastSuccess, Feed(ChargeState.NotCharging).LastSuccess);
    }

    [Theory]
    [InlineData(ChargeState.NotCharging)]
    [InlineData(ChargeState.Unknown)]
    public async Task DirectMeasurementAtTheSameLevelCanConfirmWindowsAfterUnplug(ChargeState flag)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        adapter.OverrideRead = Observation.Report(clock.Cell(7, charge: ChargeState.Charging, source: Origin.Windows));
        await monitor.RefreshAsync();
        clock.Advance();
        adapter.OverrideRead = Observation.Report(clock.Cell(7, charge: flag, source: Origin.Windows));
        await monitor.RefreshAsync(true);
        var uncertain = Assert.Single(monitor.ReviewReminders(sink).Cards);
        if (flag == ChargeState.NotCharging) Assert.Null(uncertain.Percent);
        else Assert.Equal(ChargeState.Unknown, uncertain.ConfirmedBattery!.Charge);
        Assert.Empty(sink.Sent);
        // The unambiguous GATT sample can arrive in the very same tick.
        adapter.Push!(Observation.Report(clock.Cell(7, source: Origin.Gatt)));
        Assert.Equal(7, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Equal(7, Assert.Single(sink.Sent).Percent);
        Assert.False(monitor.HasDueReads());
    }

    [Fact]
    public async Task ChargeCycleDuringTimeoutFencesLateLevelsWithoutShowingTheFailedGauge()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        adapter.OverrideRead = Observation.Report(clock.Cell(16, source: Origin.Gatt));
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(1);
        adapter.OverrideRead = Observation.Fault(Failure.Timeout);
        await monitor.RefreshAsync(true);
        clock.AdvanceSeconds(1);
        adapter.Push!(Status(Cell.Main, clock.GetUtcNow(), ChargeState.Charging));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        clock.AdvanceSeconds(1);
        var old = clock.Cell(8, source: Origin.Gatt);
        clock.AdvanceSeconds(1);
        adapter.Push!(BatteryServiceCodec.StatusNotification([0, 0x41, 0], Cell.Main, clock.GetUtcNow(), clock.GetUtcNow())!);
        adapter.Push!(Observation.Report(old with { ReadAt = clock.GetUtcNow() }));
        Assert.Null(Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Empty(sink.Sent);
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(clock.Cell(8, source: Origin.Gatt)));
        Assert.Equal(8, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Equal(8, Assert.Single(sink.Sent).Percent);
    }

    [Theory]
    [InlineData("2A19")]
    [InlineData("same")]
    [InlineData("2BED")]
    [InlineData("late-power")]
    [InlineData("late-status")]
    [InlineData("late-level")]
    [InlineData("fault")]
    [InlineData("fault-then-level")]
    [InlineData("confirmed")]
    public async Task OnlyConfirmedDischargeEndsChargingBeforeAStatusOnlyUnplug(string step)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        Cell Level(byte percent, byte power) => BatteryServiceCodec.ParseStatus([2, power, 0, percent],
            "L", clock.GetUtcNow(), BatteryPosition.Left)!;
        bool delayed = step.StartsWith("late-", StringComparison.Ordinal);
        bool failed = step.StartsWith("fault", StringComparison.Ordinal);
        adapter.OverrideRead = new(LinkState.Online,
            [Level(7, delayed ? (byte)0x41 : (byte)0x29), Component("R", BatteryPosition.Right, 78, clock.GetUtcNow())],
            IsSnapshot: true);
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(20);
        var earlier = Level(7, 0x29);
        var oldDischarge = Level(8, 0x41);
        clock.AdvanceSeconds(20);
        if (failed)
        {
            adapter.OverrideRead = Observation.Fault(Failure.Timeout);
            await monitor.RefreshAsync(true);
            clock.AdvanceSeconds(1);
        }
        if (step == "late-status")
            adapter.Push!(BatteryServiceCodec.StatusNotification([0, 1, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
        else if (step != "fault")
        {
            var value = step switch
            {
                "confirmed" => Level(8, 0x41),
                "2BED" => Level(8, 1),
                _ => BatteryServiceCodec.Parse([step == "same" ? (byte)7 : (byte)8], "L", clock.GetUtcNow())!
                    with { Position = BatteryPosition.Left }
            };
            adapter.Push!(Observation.Report(value));
        }
        if (step is "late-power" or "late-status") adapter.Push!(Status("L", earlier.ReadAt, ChargeState.Charging));
        if (step == "late-level") adapter.Push!(Observation.Report(earlier with { ReadAt = clock.GetUtcNow() }));
        if (step != "confirmed")
        {
            var beforeUnplug = Assert.Single(monitor.ReviewReminders(sink).Cards);
            Assert.Empty(sink.Sent);
            Assert.Equal(step switch { "fault" => (int?)null, "same" or "late-status" => 7, _ => 8 }, beforeUnplug.Percent);
            if (step != "fault") Assert.Equal(ChargeState.Unknown, beforeUnplug.ConfirmedBattery!.Charge);
        }
        // A failed poll also has its own full-snapshot retry deadline.
        // Keep this sequence inside that deadline to isolate the plug event.
        clock.AdvanceSeconds(failed ? 1 : 300);
        adapter.Push!(BatteryServiceCodec.StatusNotification([0, 0x41, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
        if (step == "fault") adapter.Push!(Observation.Report(oldDischarge with { ReadAt = clock.GetUtcNow() }));
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        if (step == "confirmed")
        {
            Assert.Equal(8, card.Percent);
            Assert.Equal(8, Assert.Single(sink.Sent).Percent);
            Assert.False(monitor.HasDueReads());
            return;
        }
        Assert.Empty(sink.Sent);
        Assert.Equal(failed ? (int?)null : 78, card.Percent);
        Assert.True(monitor.HasDueReads());
        clock.AdvanceSeconds(1);
        adapter.Push!(Observation.Report(Level(8, 0x41)));
        Assert.Equal(8, Assert.Single(monitor.ReviewReminders(sink).Cards).Percent);
        Assert.Equal(8, Assert.Single(sink.Sent).Percent);
        Assert.False(monitor.HasDueReads());
    }

    [Theory]
    [InlineData("level")]
    [InlineData("status")]
    [InlineData("status-then-unknown")]
    [InlineData("absent")]
    [InlineData("disconnect")]
    public void DelayedChargeCannotOverrideConfirmedPowerOrReviveAMissingPart(string step)
    {
        var clock = new Clock();
        var telemetry = new Telemetry(time: clock);
        void Feed(Observation report) => telemetry.Apply(report, clock.GetUtcNow());
        void Discharge() => Feed(BatteryServiceCodec.StatusNotification(
            [0, 0x41, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
        void Level() => Feed(Observation.Report(Component("L", BatteryPosition.Left, 45, clock.GetUtcNow())));
        Level();
        clock.AdvanceSeconds(1);
        var delayed = Status("L", clock.GetUtcNow(), ChargeState.Charging);
        clock.AdvanceSeconds(1);
        switch (step)
        {
            case "level": Level(); break;
            case "status": Discharge(); break;
            case "status-then-unknown":
                Discharge();
                clock.AdvanceSeconds(1);
                Feed(BatteryServiceCodec.StatusNotification([0, 1, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
                break;
            case "absent": Feed(new(LinkState.Online, []) { Absent = [new("L", clock.GetUtcNow())] }); break;
            case "disconnect": Feed(Observation.Fault(Failure.Disconnected, LinkState.Offline)); break;
        }
        var before = telemetry.View(Peer, false, clock.GetUtcNow());
        Feed(delayed);
        Assert.Equal(before.Current, telemetry.View(Peer, false, clock.GetUtcNow()).Current);
        clock.AdvanceSeconds(1);
        Discharge();
        var after = telemetry.View(Peer, false, clock.GetUtcNow());
        Assert.False(after.WaitingAfterCharge);
        Assert.Equal(step is "absent" or "disconnect" ? (int?)null : 45, after.Percent);
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("poll")]
    [InlineData("unknown")]
    [InlineData("status-unknown")]
    [InlineData("supply-unknown")]
    [InlineData("battery-powered")]
    [InlineData("omitted")]
    [InlineData("timeout")]
    [InlineData("disconnect")]
    [InlineData("continuous")]
    public async Task DischargeContinuityDoesNotDependOnRenderingTheInterruption(string step)
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        var history = new BatteryHistory(null, clock.GetUtcNow(), clock: clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new() { HistoryEnabled = true }, clock);
        Cell Right() => Component("R", BatteryPosition.Right, 100, clock.GetUtcNow());
        Observation Both(int level) => new(LinkState.Online,
            [Component("L", BatteryPosition.Left, level, clock.GetUtcNow()), Right()], IsSnapshot: true);
        void Observe() => history.Observe(monitor.Snapshot(), clock.GetUtcNow());
        void Remove() => adapter.Push!(new(LinkState.Online, []) { Absent = [new("L", clock.GetUtcNow())] });
        IReadOnlyList<HistoryPoint> Points(string part) => history.For(Peer.Id, part, DateTimeOffset.UnixEpoch);
        HistoryAnalysis Analyze() => BatteryHistory.Analyze(Points("L"),
            Assert.Single(monitor.Snapshot()).ConfirmedBattery, clock.GetUtcNow());
        adapter.OverrideRead = Both(99);
        await monitor.RefreshAsync();
        Observe();
        for (int i = 1; i <= 12; ++i)
        {
            clock.Advance(10);
            adapter.Push!(Both(99 - i));
            Observe();
        }
        Assert.NotNull(Analyze().Remaining);
        clock.AdvanceSeconds(599);
        switch (step)
        {
            case "absent": Remove(); break;
            case "timeout": adapter.Push!(Observation.Fault(Failure.Timeout)); break;
            case "disconnect": adapter.Push!(Observation.Fault(Failure.Disconnected, LinkState.Offline)); break;
            case "unknown": adapter.Push!(Observation.Report(Component("L", BatteryPosition.Left, 87,
                clock.GetUtcNow(), ChargeState.Unknown))); break;
            case "status-unknown":
                adapter.Push!(BatteryServiceCodec.StatusNotification([0, 1, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
                break;
            case "supply-unknown":
                // Not charging, but one power input is indeterminate. This
                // cannot establish uninterrupted discharge on the battery.
                adapter.Push!(BatteryServiceCodec.StatusNotification([0, 0x65, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
                break;
            case "battery-powered":
                adapter.Push!(BatteryServiceCodec.StatusNotification([0, 0x61, 0], "L", clock.GetUtcNow(), clock.GetUtcNow())!);
                break;
            case "omitted":
                adapter.OverrideRead = new(LinkState.Online, [Right()], IsSnapshot: true);
                await monitor.RefreshAsync(true);
                break;
        }
        clock.AdvanceSeconds(1);
        if (step == "poll")
            adapter.DuringRead = () => { Remove(); clock.AdvanceSeconds(1); adapter.OverrideRead = Both(86); };
        adapter.OverrideRead = Both(86);
        await monitor.RefreshAsync(true);
        Observe();
        bool continuous = step is "continuous" or "battery-powered";
        Assert.Equal(!continuous, Points("L")[^1].BreakBefore);
        Assert.Equal(step is "timeout" or "disconnect", Points("R")[^1].BreakBefore);
        Assert.Equal(continuous, Analyze().Remaining.HasValue);
        clock.Advance(10);
        adapter.Push!(Both(85));
        Observe();
        Assert.False(Points("L")[^1].BreakBefore);
    }
}
