using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic 17-byte reports and virtual time. No physical USB traffic.
public sealed class ReceiverLinkTests
{
    private readonly Clock clock = new();
    private static readonly HidInterface Pipe = new("pipe", 0x373B, 0x1303, 0x0120, 1, 0xff02, 2, 17, 17, 0);
    private static readonly HidInterface Tag = new("tag", 0x373B, 0x1303, 0x0120, 1, 0xff04, 2, 0, 0, 8);
    private static readonly Endpoint Radio = HidCatalog.Classify(new(new("rx", LinkKind.Usb),
        "Wireless mouse 8k dongle-M", DeviceKind.Receiver, LinkState.Unknown, Interfaces: [Pipe, Tag, Pipe with { HandleKey = "mouse", Page = 1, Usage = 2, Interface = 0 }]));

    [Fact]
    public async Task TwoMouseCollectionsOnTheVerifiedReceiverShareOneWakeRead()
    {
        var primary = Radio.Interfaces!.Single(p => p.Page == 1);
        var radio = Radio with { Interfaces = [.. Radio.Interfaces!,
            primary with { Interface = 1, HandleKey = "mouse-col08" },
            primary with { Interface = 2, Usage = 6, HandleKey = "keyboard" }] };
        var bus = new Bus { Awake = false };
        await using var monitor = new DeviceMonitor(new Inventory(radio), [new HidBatteryAdapter(bus, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var target = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.True(target.Matches(DeviceKind.Mouse, "mouse"));
        Assert.True(target.Matches(DeviceKind.Mouse, "mouse-col08"));
        Assert.False(target.Matches(DeviceKind.Mouse, "keyboard"));
        Assert.False(target.Matches(DeviceKind.Keyboard, "mouse-col08"));
        Assert.False(monitor.RequestReceiverWake(target with { AlternateInterfaceKey = "other" }));
        bus.Awake = true;
        Assert.True(monitor.RequestReceiverWake(target));
        Assert.False(monitor.RequestReceiverWake(target));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((2, 1), (bus.Links, bus.Batteries));
        Assert.Equal(63, Assert.Single(monitor.Snapshot()).Percent);
    }

    private static byte[] Packet(byte command, params byte[] data)
    {
        byte[] packet = new byte[17];
        packet[0] = 8;
        packet[1] = command;
        packet[5] = (byte)data.Length;
        data.CopyTo(packet, 6);
        packet[16] = unchecked((byte)(0x55 - packet.Sum(b => b)));
        return packet;
    }

    private sealed class Bus : IStatusTransport
    {
        public bool Awake = true;
        public byte Level = 63;
        public byte Owner = 1;
        public int Links, Batteries;
        public Failure Error;
        public Failure BatteryError;
        public TaskCompletionSource? Hold;
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (query == StatusQuery.ReceiverLink)
            {
                Links++;
                if (Hold != null)
                {
                    Entered.TrySetResult();
                    await Hold.Task;
                }
                if (Error == Failure.InvalidReport) return Packet(3, 2);
                if (Error != Failure.None) throw new DeviceException(Error);
                return Packet(3, (byte)(Awake ? 1 : 0), Owner, 2, 3);
            }
            Assert.Equal(StatusQuery.Battery, query);
            Batteries++;
            if (BatteryError != Failure.None) throw new DeviceException(BatteryError);
            return Packet(4, Level, 0);
        }
    }

    [Theory]
    [InlineData(false, true, 6, 0, 6)]
    [InlineData(false, false, 6, 0, 6)]
    [InlineData(true, true, 40, 20, 20)]
    [InlineData(true, false, 20, 20, 20)]
    public async Task OneVirtualHourIncludesOrdinaryPollsAndNoOfflineFastPolling(
        bool online, bool idle, int links, int batteries, int scans)
    {
        var bus = new Bus { Awake = online };
        var inventory = new Inventory(Radio);
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(bus, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        for (int second = 1; second < 3600; second++)
        {
            clock.AdvanceSeconds(1);
            await monitor.CheckReceiverLinksAsync(idle);
            if (second % 30 == 0 && monitor.HasDueReads()) await monitor.RefreshAsync();
        }
        Assert.Equal((links, batteries, scans), (bus.Links, bus.Batteries, inventory.ScanCount));
    }

    [Fact]
    public async Task VirtualHourOfKeyboardInputKeepsTheIdleBudgetAndNormalPollingCadence()
    {
        var bus = new Bus();
        var inventory = new Inventory(Radio);
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(bus, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        int observedSeconds = 0;
        for (int second = 1; second < 3600; second++)
        {
            var targets = monitor.ReceiverActivityTargets();
            if (targets.Count != 0)
            {
                Assert.True(Assert.Single(targets).ObserveOnly);
                observedSeconds++;
            }
            clock.AdvanceSeconds(1);
            await monitor.CheckReceiverLinksAsync(false, targets);
            if (second % 30 == 0 && monitor.HasDueReads()) await monitor.RefreshAsync();
        }
        Assert.Equal((40, 20, 20), (bus.Links, bus.Batteries, inventory.ScanCount));
        Assert.Equal(20 * 3, observedSeconds);
    }

    [Fact]
    public async Task BusyKeyboardCannotHideAQuietMouseAndInputNeverWakesDuringObservation()
    {
        var bus = new Bus();
        var inventory = new Inventory(Radio);
        await using var monitor = new DeviceMonitor(inventory, [new HidBatteryAdapter(bus, clock)],
            new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        bus.Awake = false;
        clock.AdvanceSeconds(125);
        await monitor.CheckReceiverLinksAsync(false, []);
        var observer = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.True(observer.ObserveOnly);
        Assert.False(monitor.RequestReceiverWake(observer));
        Assert.False(monitor.RequestReceiverWake(observer with { ObserveOnly = false }));
        Assert.Equal(TimeSpan.FromSeconds(3), monitor.NextReceiverCheckDelay());
        for (int i = 0; i < 8; i++) await monitor.CheckReceiverLinksAsync(false, [observer]);
        Assert.Equal((1, 1), (bus.Links, bus.Batteries));
        clock.AdvanceSeconds(3);
        await monitor.CheckReceiverLinksAsync(false, [observer]);
        Assert.Equal((2, 1, 1), (bus.Links, bus.Batteries, inventory.ScanCount));
        Assert.True(Assert.Single(monitor.Snapshot()).Active.ReceiverReportsOffline);
        var wake = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.False(wake.ObserveOnly);
        Assert.False(monitor.RequestReceiverWake(observer));
        bus.Awake = true;
        Assert.True(monitor.RequestReceiverWake(wake));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false, []);
        Assert.Equal((3, 2), (bus.Links, bus.Batteries));
        Assert.Equal(63, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData("motion")]
    [InlineData("unavailable")]
    [InlineData("wrong-pointer")]
    [InlineData("stale-session")]
    [InlineData("removed")]
    [InlineData("watcher-lost")]
    [InlineData("late")]
    public async Task BusySessionCannotBypassPointerConfirmation(string scenario)
    {
        var bus = new Bus();
        var discovery = new Inventory(Radio);
        bool ready = true;
        await using var monitor = new DeviceMonitor(discovery, [new HidBatteryAdapter(bus, clock)],
            new(), clock, automaticReadReady: () => ready);
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(125);
        await monitor.CheckReceiverLinksAsync(false, []);
        var target = Assert.Single(monitor.ReceiverActivityTargets());
        if (scenario == "unavailable") monitor.SetReceiverListenerFailures(true, false);
        if (scenario == "removed") discovery.Remove(new(Radio.BusId));
        if (scenario == "watcher-lost") ready = false;
        clock.AdvanceSeconds(scenario == "late" ? 60 : 3);
        ReceiverWakeTarget[] quiet = scenario switch
        {
            "motion" => [],
            "wrong-pointer" => [target with { InterfaceKey = "another" }],
            "stale-session" => [target with { Session = target.Session + 1 }],
            _ => [target]
        };
        await monitor.CheckReceiverLinksAsync(false, quiet);
        await monitor.CheckReceiverLinksAsync(false, [target]);
        Assert.Equal((1, 1), (bus.Links, bus.Batteries));
        Assert.Empty(monitor.ReceiverActivityTargets());
        Assert.Null(monitor.NextReceiverCheckDelay());
    }

    [Fact]
    public async Task MouseSleepsAndReturnsWithTheSameLevelWithoutAnyDiscoveryEvent()
    {
        var bus = new Bus();
        var discovery = new Inventory(Radio);
        var prefs = new Preferences();
        prefs.Groups[Radio.Id] = prefs.Groups[new ChannelKey("cable", LinkKind.Cable).Id] = "mouse";
        prefs.Devices["mouse"] = new(ShowOnTaskbar: true);
        await using var monitor = new DeviceMonitor(discovery, [new HidBatteryAdapter(bus, clock)], prefs, clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        var id = card.Device.Id;
        Assert.Equal(63, card.Percent);
        Assert.Single(TaskbarDevices.Select([card], false));
        int changes = 0, saves = 0;
        monitor.Changed += () => changes++;
        monitor.SaveRequested += _ => saves++;
        Assert.Equal(TimeSpan.FromSeconds(125), monitor.NextReceiverCheckDelay());
        bus.Awake = false;
        clock.AdvanceSeconds(124);
        await monitor.CheckReceiverLinksAsync(true);
        Assert.Equal((1, 1, 0, 0), (bus.Links, bus.Batteries, changes, saves));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(true);
        var asleep = Assert.Single(monitor.Snapshot());
        Assert.True(asleep.Active.ReceiverReportsOffline);
        Assert.Null(asleep.Percent);
        Assert.Empty(TaskbarDevices.Select([asleep], false));
        Assert.Null(monitor.NextReceiverCheckDelay());
        var hint = Assert.Single(monitor.ReceiverActivityTargets());
        for (int i = 0; i < 60; i++)
        {
            clock.AdvanceSeconds(2);
            await monitor.CheckReceiverLinksAsync(i % 2 == 0);
        }
        Assert.Equal((2, 1, 1), (bus.Links, bus.Batteries, changes));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        bus.Awake = true;
        Assert.True(monitor.RequestReceiverWake(hint));
        Assert.False(monitor.RequestReceiverWake(hint));
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(TimeSpan.FromMilliseconds(450), monitor.NextReceiverCheckDelay());
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        var awake = Assert.Single(monitor.Snapshot());
        Assert.Equal((3, 2, 2, 1), (bus.Links, bus.Batteries, changes, discovery.ScanCount));
        Assert.Equal(63, awake.Percent);
        Assert.Equal(id, awake.Device.Id);
        Assert.True(awake.Active.LastSuccess > card.Active.LastSuccess);
        Assert.False(awake.Active.ReceiverReportsOffline);
        Assert.Single(TaskbarDevices.Select([awake], false));
    }

    [Theory]
    [InlineData(Failure.Timeout)]
    [InlineData(Failure.InvalidReport)]
    [InlineData(Failure.AccessDenied)]
    [InlineData(Failure.Busy)]
    public async Task UncertainLinkIsNotAReportOfSleepAndDoesNotPostponeRegularBatteryReads(Failure error)
    {
        var bus = new Bus();
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        bus.Error = error;
        clock.AdvanceSeconds(125);
        await monitor.CheckReceiverLinksAsync(true);
        var current = Assert.Single(monitor.Snapshot());
        Assert.False(current.Active.ReceiverReportsOffline);
        Assert.Equal(63, current.Percent);
        Assert.Null(monitor.NextReceiverCheckDelay());
        clock.AdvanceSeconds(54);
        await monitor.CheckReceiverLinksAsync(true);
        Assert.Equal(2, bus.Links);
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(true);
        Assert.Equal(2, bus.Links);
        Assert.True(monitor.HasDueReads());
        bus.Error = Failure.None;
        bus.Level = 59;
        await monitor.RefreshAsync();
        Assert.Equal(59, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(2, bus.Batteries);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(55)]
    public async Task ZeroOnWakePermitsOnlyOneEarlyRetry(byte next)
    {
        var bus = new Bus { Awake = false, Level = 0 };
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        bus.Awake = true;
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(2);
        await monitor.CheckReceiverLinksAsync(false);
        var pending = Assert.Single(monitor.Snapshot());
        Assert.False(pending.Active.ReceiverReportsOffline);
        Assert.Null(pending.Percent);
        Assert.Equal(Failure.Pending, pending.Active.Error);
        bus.Level = next;
        clock.AdvanceSeconds(2);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(next == 0 ? null : (int?)next, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(2, bus.Batteries);
        if (next == 0) Assert.Null(monitor.NextReceiverCheckDelay());
    }

    [Fact]
    public async Task PausingHandOffAndPhysicalRemovalStopChecksAndLateRepliesAreDiscarded()
    {
        var bus = new Bus { Awake = false };
        var discovery = new Inventory(Radio);
        await using var monitor = new DeviceMonitor(discovery, [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        monitor.Suspend(PauseCause.ScreenLock);
        clock.Advance();
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Null(monitor.NextReceiverCheckDelay());
        Assert.Equal(1, bus.Links);
        await monitor.ResumeAsync();
        Assert.True(await monitor.ReleaseBusAsync(Radio.BusId));
        clock.Advance();
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Null(monitor.NextReceiverCheckDelay());
        Assert.Equal(2, bus.Links);
        monitor.RestoreBus(Radio.BusId);
        await monitor.RefreshAsync();
        bus.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bus.Awake = true;
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(2);
        var read = monitor.CheckReceiverLinksAsync(false);
        try
        {
            await bus.Entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await monitor.CheckReceiverLinksAsync(false);
            Assert.Equal(4, bus.Links);
            discovery.Remove(new(Radio.BusId));
        }
        finally { bus.Hold.TrySetResult(); }
        await read;
        Assert.Null(monitor.NextReceiverCheckDelay());
        Assert.Equal(0, bus.Batteries);
        Assert.All(monitor.Snapshot(), card =>
        {
            Assert.False(card.Active.ReceiverReportsOffline);
            Assert.Null(card.Percent);
        });
    }

    [Fact]
    public async Task ChangedRadioIdentityRequiresItsOwnReading()
    {
        var bus = new Bus();
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.Snapshot());
        bus.Owner = 5;
        bus.Level = 81;
        clock.AdvanceSeconds(125);
        await monitor.CheckReceiverLinksAsync(true);
        var other = monitor.Snapshot().Single(c => c.Percent.HasValue);
        Assert.Equal(81, other.Percent);
        Assert.NotEqual(first.Device.Id, other.Device.Id);
        Assert.Equal(2, bus.Batteries);
    }

    [Fact]
    public async Task RepairedMouseCannotInheritLastOwnersBatteryWhenItsFirstReadTimesOut()
    {
        var bus = new Bus();
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var old = Assert.Single(monitor.Snapshot());
        bus.Owner++;
        bus.BatteryError = Failure.Timeout;
        clock.AdvanceSeconds(125);
        await monitor.CheckReceiverLinksAsync(true);
        var uncertain = Assert.Single(monitor.Snapshot());
        Assert.Null(uncertain.Percent);
        Assert.False(uncertain.Active.ReceiverReportsOffline);
        Assert.Equal(TimeSpan.FromSeconds(2), monitor.NextReceiverCheckDelay());
        bus.BatteryError = Failure.None;
        bus.Level = 82;
        clock.AdvanceSeconds(2);
        await monitor.CheckReceiverLinksAsync(false);
        var awake = monitor.Snapshot().Single(c => c.Percent.HasValue);
        Assert.NotEqual(old.Device.Id, awake.Device.Id);
        Assert.Equal(82, awake.Percent);
    }

    [Fact]
    public async Task OtherReceiversAndUnverifiedLayoutsCannotBeChecked()
    {
        var bus = new Bus();
        await using var adapter = new HidBatteryAdapter(bus, clock);
        foreach (var endpoint in new[] {
            Radio with { PreviewProtocol = true }, Radio with { PollSensitive = true },
            Radio with { Interfaces = [Pipe] }, Radio with { UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting },
            Radio with { Name = "Node 75 LP Dongle" }, Radio with { ListenOnly = true } })
        {
            var ex = await Assert.ThrowsAsync<DeviceException>(() =>
                adapter.ReadLinkChangeAsync(endpoint, new(false), default));
            Assert.Equal(Failure.Unsupported, DeviceErrors.From(ex));
        }
        Assert.Equal(0, bus.Links + bus.Batteries);
    }

    [Fact]
    public async Task BoundBluetoothOnlyBlocksAReceiverWakeWhileItsReadingIsFresh()
    {
        var bluetooth = new Endpoint(new("blue", LinkKind.Bluetooth), "other mode", DeviceKind.Mouse,
            LinkState.Online, SystemPercent: 58);
        var prefs = new Preferences();
        prefs.Groups[Radio.Id] = prefs.Groups[bluetooth.Id] = "pair";
        var bus = new Bus { Awake = false };
        var discovery = new Inventory(Radio, bluetooth);
        var fallback = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(58, source: Origin.Windows))));
        await using var monitor = new DeviceMonitor(discovery, [new HidBatteryAdapter(bus, clock), fallback], prefs,
            clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Equal(58, Assert.Single(monitor.Snapshot()).Percent);
        clock.AdvanceSeconds(599);
        Assert.Empty(monitor.ReceiverActivityTargets());
        clock.AdvanceSeconds(2);
        var hint = Assert.Single(monitor.ReceiverActivityTargets());
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal((1, 0), (bus.Links, bus.Batteries));
        Assert.True(monitor.RequestReceiverWake(hint));
        bus.Awake = true;
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((2, 1), (bus.Links, bus.Batteries));
        Assert.Equal(63, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task CableWinsAndUnplugRechecksTheBoundReceiverImmediately()
    {
        var wire = new Endpoint(new("cable", LinkKind.Cable), "wired", DeviceKind.Mouse, LinkState.Online);
        var discovery = new Inventory(Radio);
        var prefs = new Preferences();
        prefs.Groups[Radio.Id] = prefs.Groups[wire.Id] = "pair";
        var bus = new Bus { Awake = false };
        var fallback = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(92))));
        await using var monitor = new DeviceMonitor(discovery, [new HidBatteryAdapter(bus, clock), fallback], prefs, clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        Assert.Single(monitor.ReceiverActivityTargets());
        Assert.Null(monitor.NextReceiverCheckDelay());
        discovery.Items = [Radio, wire];
        await monitor.RefreshAsync();
        Assert.Equal(92, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Null(monitor.NextReceiverCheckDelay());
        Assert.Empty(monitor.ReceiverActivityTargets());
        clock.AdvanceSeconds(31);
        bus.Awake = true;
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((1, 0), (bus.Links, bus.Batteries));
        discovery.Items = [Radio];
        discovery.Remove(new(wire.BusId));
        await monitor.RefreshAsync();
        Assert.Equal(63, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal((2, 1), (bus.Links, bus.Batteries));
    }

    [Fact]
    public async Task LongOfflineBackoffAndWallClockCorrectionsDoNotBlockWake()
    {
        var bus = new Bus { Awake = false };
        var discovery = new Inventory(Radio);
        await using var monitor = new DeviceMonitor(discovery, [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        for (int i = 0; i < 6; i++)
        {
            clock.Advance(15);
            await monitor.RefreshAsync();
        }
        Assert.False(monitor.HasDueReads());
        clock.AdjustClock(-45);
        Assert.True(monitor.RequestReceiverWake(Assert.Single(monitor.ReceiverActivityTargets())));
        clock.AdvanceSeconds(2);
        bus.Awake = true;
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(63, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal((6, 7, 1), (discovery.ScanCount, bus.Links, bus.Batteries));
    }

    [Fact]
    public async Task PauseOneDeviceStopsLinkChecksUntilMonitoringIsRestored()
    {
        var bus = new Bus { Awake = false };
        await using var monitor = new DeviceMonitor(new Inventory(Radio), [new HidBatteryAdapter(bus, clock)], new(), clock, automaticReadReady: () => true);
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        monitor.Configure(card.Id, card.Options with { Paused = true });
        Assert.Null(monitor.NextReceiverCheckDelay());
        Assert.Empty(monitor.ReceiverActivityTargets());
        clock.Advance();
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal(1, bus.Links);
        monitor.Configure(card.Id, card.Options);
        await monitor.RefreshAsync();
        Assert.Single(monitor.ReceiverActivityTargets());
        Assert.Null(monitor.NextReceiverCheckDelay());
    }
}
