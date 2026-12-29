using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BluetoothTests
{
    private readonly Clock time = new();

    private sealed class RadioEvents(params Endpoint[] devices) : IDiscovery, IBluetoothConnectionEvents, IBluetoothPropertySnapshot
    {
        public event Action? Changed;
        public event Action<DeviceRemoval>? Removed;
        public event Action<string>? BluetoothConnected;
        public bool Subscribed => BluetoothConnected != null;
        public Endpoint[] Items { get; set; } = devices;
        public List<(bool Classic, bool LowEnergy)> Snapshots { get; } = [];
        public Task<IReadOnlyList<Endpoint>>? Held { get; init; }
        public Task<IReadOnlyList<Endpoint>> ReadBluetoothPropertiesAsync(bool classic, bool lowEnergy, CancellationToken token)
        {
            Snapshots.Add((classic, lowEnergy));
            return Held ?? Task.FromResult<IReadOnlyList<Endpoint>>(Items);
        }
        public void Connect(string key)
        {
            BluetoothConnected?.Invoke(key);
            Changed?.Invoke();
        }
        public void Remove(string key) => Removed?.Invoke(new(key));
        public Task<ScanResult> ScanAsync(CancellationToken cancellationToken) => Task.FromResult(new ScanResult(Items));
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task LatePropertiesAfterReconnectionShareOneSnapshotAndDoNotRepeatGatt()
    {
        var keyboard = new Endpoint(new("keyboard", LinkKind.BluetoothLE), "fixture", DeviceKind.Keyboard,
            LinkState.Offline, SystemPercent: 31);
        var mouse = new Endpoint(new("mouse", LinkKind.Bluetooth), "fixture", DeviceKind.Mouse, LinkState.Offline);
        var events = new RadioEvents(keyboard, mouse);
        var service = new BatteryService(time) { Failure = Failure.Disconnected };
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time, service)], new(), time);
        await monitor.RefreshAsync();
        Assert.Null(monitor.NextReceiverCheckDelay());
        keyboard = keyboard with { Connection = LinkState.Online };
        mouse = mouse with { Connection = LinkState.Online };
        events.Items = [keyboard, mouse];
        await monitor.RefreshAsync();
        Assert.Equal(1, service.Reads);
        Assert.Equal(TimeSpan.FromSeconds(3), monitor.NextReceiverCheckDelay());
        time.AdvanceSeconds(2);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Empty(events.Snapshots);
        events.Items = [keyboard with { SystemPercent = 33 }, mouse with { SystemPercent = 71 }];
        time.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((true, true), Assert.Single(events.Snapshots));
        Assert.Equal(1, service.Reads);
        Assert.Equal(0, service.Watches);
        Assert.Equal([33, 71], monitor.Snapshot().Select(card => card.Percent).Order());
        Assert.All(monitor.Snapshot(), card => Assert.Equal(Origin.Windows, card.ConfirmedBattery?.Source));
        Assert.Null(monitor.NextReceiverCheckDelay());
    }

    [Theory]
    [InlineData("stale")]
    [InlineData("conflict")]
    [InlineData("other-radio")]
    [InlineData("offline")]
    [InlineData("duplicate")]
    [InlineData("valid")]
    public async Task FailedWakeOnlyAcceptsAnUnambiguousChangedWindowsProperty(string sample)
    {
        var radio = new Endpoint(new("ble", LinkKind.BluetoothLE), "fixture", DeviceKind.Keyboard, LinkState.Online,
            SystemPercent: 31) { RadioHint = "same-radio" };
        var events = new RadioEvents(radio);
        var service = new BatteryService(time) { Failure = Failure.Disconnected };
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time, service)], new(), time);
        await monitor.RefreshAsync(true);
        Assert.Null(monitor.NextReceiverCheckDelay());
        events.Connect(radio.BusId);
        await monitor.RefreshAsync();
        Assert.Equal(2, service.Reads);
        var updated = radio with { SystemPercent = 45 };
        events.Items = sample switch
        {
            "stale" => [radio],
            "conflict" => [updated with { DiscoveryError = Failure.InvalidReport }],
            "other-radio" => [updated with { RadioHint = "other-radio" }],
            "offline" => [updated with { Connection = LinkState.Offline }],
            "duplicate" => [updated, updated],
            _ => [updated]
        };
        time.AdvanceSeconds(3);
        for (int n = 0; n < 5; n++) await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((false, true), Assert.Single(events.Snapshots));
        Assert.Equal(2, service.Reads);
        Assert.Equal(sample == "valid" ? 45 : (int?)null, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Null(monitor.NextReceiverCheckDelay());
    }

    [Fact]
    public async Task ExpiredBoundRadioDoesNotSuppressTheOneShotPropertyReview()
    {
        var radio = new Endpoint(new("receiver", LinkKind.Receiver), "other mode", DeviceKind.Mouse, LinkState.Unknown);
        var bluetooth = new Endpoint(new("bluetooth", LinkKind.Bluetooth), "returning", DeviceKind.Mouse, LinkState.Offline);
        var prefs = new Preferences();
        prefs.Groups[radio.Id] = prefs.Groups[bluetooth.Id] = "pair";
        var events = new RadioEvents(radio, bluetooth);
        var old = time.Cell(29);
        var adapter = new TestBrand((d, _) => Task.FromResult(d.IsBluetooth
            ? Observation.Fault(Failure.Unsupported) : Observation.Report(old)));
        await using var monitor = new DeviceMonitor(events, [adapter], prefs, time);
        await monitor.RefreshAsync();
        Assert.Equal(29, Assert.Single(monitor.Snapshot()).Percent);
        time.Advance(11);
        bluetooth = bluetooth with { Connection = LinkState.Online };
        events.Items = [radio, bluetooth];
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(TimeSpan.FromSeconds(3), monitor.NextReceiverCheckDelay());
        events.Items = [radio, bluetooth with { SystemPercent = 42 }];
        time.AdvanceSeconds(3);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((true, false), Assert.Single(events.Snapshots));
        Assert.Equal(42, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task RepeatedBluetoothReconnectsHaveAPerRadioPropertyReviewBudget()
    {
        var radio = new Endpoint(new("mouse", LinkKind.Bluetooth), "fixture", DeviceKind.Mouse, LinkState.Offline);
        var events = new RadioEvents(radio);
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time)], new(), time);
        for (int i = 0; i < 3; i++)
        {
            if (i == 2) time.AdvanceSeconds(30);
            events.Items = [radio];
            await monitor.RefreshAsync();
            events.Items = [radio with { Connection = LinkState.Online }];
            await monitor.RefreshAsync();
            time.AdvanceSeconds(3);
            await monitor.CheckReceiverLinksAsync(false);
            Assert.Equal(i == 2 ? 2 : 1, events.Snapshots.Count);
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        }
    }

    [Fact]
    public async Task DelayedSnapshotCannotUndoASecondDisconnect()
    {
        var radio = new Endpoint(new("mouse", LinkKind.Bluetooth), "fixture", DeviceKind.Mouse, LinkState.Offline);
        var held = new TaskCompletionSource<IReadOnlyList<Endpoint>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var events = new RadioEvents(radio) { Held = held.Task };
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time)], new(), time);
        await monitor.RefreshAsync();
        events.Items = [radio with { Connection = LinkState.Online }];
        await monitor.RefreshAsync();
        time.AdvanceSeconds(3);
        var review = monitor.CheckReceiverLinksAsync(false);
        Assert.Equal((true, false), Assert.Single(events.Snapshots));
        events.Remove(radio.BusId);
        held.SetResult([radio with { Connection = LinkState.Online, SystemPercent = 44 }]);
        await review;
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData(DeviceKind.Keyboard)]
    [InlineData(DeviceKind.Mouse)]
    [InlineData(DeviceKind.Headset)]
    public async Task ExplicitConnectionCanRecoverOneGattPeerWhileWindowsStayedOnline(DeviceKind kind)
    {
        var first = new Endpoint(new("first", LinkKind.BluetoothLE), "fixture", kind, LinkState.Online, SystemPercent: 25);
        var peer = first with { Key = new("second", LinkKind.BluetoothLE) };
        var events = new RadioEvents(first, peer);
        var service = new BatteryService(time) { Failure = Failure.Disconnected, Level = 25 };
        await using (var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time, service)], new(), time))
        {
            await monitor.RefreshAsync(true);
            Assert.True(events.Subscribed);
            Assert.Equal(2, service.Reads);
            service.Failure = Failure.None;
            events.Connect("unknown");
            await monitor.RefreshAsync();
            Assert.False(monitor.HasDueReads());
            for (int i = 0; i < 32; i++) events.Connect(first.BusId);
            Assert.True(monitor.HasDueReads());
            Assert.Equal(2, service.Reads);
            Assert.All(monitor.Snapshot(), card => Assert.Null(card.Percent));
            await monitor.RefreshAsync();
            Assert.Equal(3, service.Reads);
            var connected = monitor.Snapshot().Single(card => card.Active.Device.Id == first.Id);
            Assert.Equal(25, connected.Percent);
            Assert.Equal(Origin.Gatt, connected.ConfirmedBattery?.Source);
            Assert.Null(monitor.Snapshot().Single(card => card.Active.Device.Id == peer.Id).Percent);
            events.Connect(first.BusId);
            await monitor.RefreshAsync();
            Assert.Equal(3, service.Reads);
        }
        Assert.False(events.Subscribed);
    }

    [Theory]
    [InlineData(Failure.Disconnected)]
    [InlineData(Failure.AccessDenied)]
    [InlineData(Failure.Unsupported)]
    public async Task RepeatedPositiveEventsCannotReviveCachedValuesOrKeepTrying(Failure error)
    {
        var device = new Endpoint(new("fixture", LinkKind.BluetoothLE), "fixture", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 10);
        var events = new RadioEvents(device);
        var service = new BatteryService(time) { Failure = Failure.Disconnected };
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time, service)], new(), time);
        await monitor.RefreshAsync(true);
        service.Failure = error;
        for (int i = 0; i < 20; i++)
        {
            events.Connect(device.BusId);
            await monitor.RefreshAsync();
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
            time.AdvanceSeconds(5);
        }
        Assert.Equal(2, service.Reads);
        Assert.False(monitor.HasDueReads());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOfflineScanOrPauseWinsAgainstAPositiveHint(bool pause)
    {
        var device = new Endpoint(new("fixture", LinkKind.BluetoothLE), "fixture", DeviceKind.Mouse, LinkState.Online);
        var events = new RadioEvents(device);
        var service = new BatteryService(time) { Failure = Failure.Disconnected };
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time, service)], new(), time);
        await monitor.RefreshAsync();
        events.Connect(device.BusId);
        if (pause) monitor.Configure(Assert.Single(monitor.Snapshot()).Id, new(Paused: true));
        else
        {
            events.Remove(device.BusId);
            events.Items = [device with { Connection = LinkState.Offline }];
        }
        events.Connect(device.BusId);
        await monitor.RefreshAsync();
        Assert.Equal(1, service.Reads);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task CableArrivingOnTheSameScanCancelsTheHintAndKeepsBackoff()
    {
        var radio = new Endpoint(new("radio", LinkKind.BluetoothLE), "fixture", DeviceKind.Keyboard, LinkState.Online);
        var cable = new Endpoint(new("usb", LinkKind.Cable), "fixture", DeviceKind.Keyboard, LinkState.Online);
        var prefs = new Preferences();
        prefs.Groups[radio.Id] = prefs.Groups[cable.Id] = "pair";
        var events = new RadioEvents(radio);
        var service = new BatteryService(time) { Failure = Failure.Disconnected };
        await using var monitor = new DeviceMonitor(events, [new BluetoothAdapter(time, service)], prefs, time);
        await monitor.RefreshAsync();
        events.Connect(radio.BusId);
        Assert.True(monitor.HasDueReads());
        events.Items = [radio, cable];
        await monitor.RefreshAsync();
        events.Connect(radio.BusId);
        await monitor.RefreshAsync();
        Assert.Equal(1, service.Reads);
        Assert.False(monitor.HasDueReads());
    }

    [Fact]
    public void HeadsetRolesNeedSpecificEvidenceAndNoConflictingDescriptions()
    {
        var roles = BatteryServiceCodec.HeadsetPositions([
            ("a", 0x010e, null), ("b", 0x010d, " left earbud "), ("c", 0x0110, "Charging Case"),
            ("d", null, "main battery 3"), ("e", 0x0106, null)]);
        Assert.Equal(BatteryPosition.Left, roles["b"]);
        Assert.Equal(BatteryPosition.Right, roles["a"]);
        Assert.Equal(BatteryPosition.Case, roles["c"]);
        Assert.Equal(BatteryPosition.Unspecified, roles["d"]);
        Assert.Equal(BatteryPosition.Main, roles["e"]);
        Assert.Equal(BatteryPosition.Case, BatteryServiceCodec.HeadsetPositions([("f", null, "充电盒")])["f"]);
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("a", 0x010d, "right earbud")]));
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("a", null, "case"), ("b", 0x0110, "充电仓")]));
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("a", 0x010d, null), ("a", 0x010e, null)]));
        Assert.Empty(BatteryServiceCodec.HeadsetPositions([("a", 0x010d, null), ("b", 0x010d, null)]));
        var box = time.Cell(56, source: Origin.Gatt) with { Position = BatteryPosition.Case };
        Assert.NotNull(BatteryServiceCodec.WithStatus(box, [1, 0x29, 0, 0x10, 1], 0x0110));
        Assert.Null(BatteryServiceCodec.WithStatus(box, [1, 0x29, 0, 0x0d, 1], 0x0110));
    }

    [Theory]
    [InlineData(Failure.AccessDenied, 63)]
    [InlineData(Failure.Unsupported, 63)]
    [InlineData(Failure.InvalidReport, null)]
    [InlineData(Failure.Disconnected, null)]
    public async Task AHeadsetCanFallBackToOneWindowsLevelWithoutManufacturingParts(Failure failure, int? expected)
    {
        var service = new BatteryService(time) { Failure = failure };
        var endpoint = new Endpoint(new("test", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset,
            LinkState.Online, SystemPercent: 63);
        await using var adapter = new BluetoothAdapter(time, service);
        var observation = await adapter.ReadFreshAsync(endpoint, CancellationToken.None);
        if (expected.HasValue)
        {
            var single = Assert.Single(observation.Cells);
            Assert.Equal(failure, observation.DirectReadError);
            Assert.Equal(Origin.Windows, single.Source);
            Assert.Equal(BatteryPosition.Unspecified, single.Position);
            Assert.Equal(expected, single.Percent);
        }
        else Assert.Equal(failure, observation.Error);
    }

    [Theory]
    [InlineData(Failure.AccessDenied, LinkState.Online, 62, Failure.None, 62)]
    [InlineData(Failure.Unsupported, LinkState.Unknown, 62, Failure.None, 62)]
    [InlineData(Failure.AccessDenied, LinkState.NoResponse, 62, Failure.None, null)]
    [InlineData(Failure.InvalidReport, LinkState.Online, 62, Failure.None, null)]
    [InlineData(Failure.Disconnected, LinkState.Unknown, 62, Failure.None, null)]
    [InlineData(Failure.AccessDenied, LinkState.Online, 62, Failure.InvalidReport, null)]
    [InlineData(Failure.AccessDenied, LinkState.Online, 255, Failure.None, null)]
    [InlineData(Failure.AccessDenied, LinkState.Online, null, Failure.None, null)]
    public async Task OnlyAValidWindowsFallbackReportsTheReason(Failure failure, LinkState state, int? percent,
        Failure discovery, int? expected)
    {
        var service = new BatteryService(time) { Failure = failure, FailedState = state };
        var endpoint = new Endpoint(new("mouse", LinkKind.BluetoothLE), "fixture", DeviceKind.Mouse,
            LinkState.Online, SystemPercent: percent, DiscoveryError: discovery);
        await using var adapter = new BluetoothAdapter(time, service);
        var result = await adapter.ReadFreshAsync(endpoint, CancellationToken.None);
        Assert.Equal(1, service.Reads);
        Assert.Equal(expected, result.Cells.SingleOrDefault()?.Percent);
        Assert.Equal(expected.HasValue ? Failure.None : failure, result.Error);
        Assert.Equal(expected.HasValue ? failure : Failure.None, result.DirectReadError);
    }

    [Theory]
    [InlineData(DeviceKind.Keyboard, LinkState.Online)]
    [InlineData(DeviceKind.Mouse, LinkState.Online)]
    [InlineData(DeviceKind.Keyboard, LinkState.Unknown)]
    [InlineData(DeviceKind.Gamepad, LinkState.Online)]
    public async Task DeniedServiceDoesNotLoseANewWindowsLevelOnManualRefresh(DeviceKind kind, LinkState serviceState)
    {
        var battery = new BatteryService(time) { Failure = Failure.AccessDenied, FailedState = serviceState };
        var device = new Endpoint(new("peripheral", LinkKind.BluetoothLE), "fixture", kind, LinkState.Online, SystemPercent: 63);
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(63, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [device with { SystemPercent = 62, SystemCharging = true }];
        time.Advance();
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(1, battery.Reads);
        Assert.Equal(62, card.Percent);
        Assert.Equal(Failure.AccessDenied, card.Active.DirectReadError);
        var level = Assert.Single(card.Active.Current);
        Assert.Equal(Origin.Windows, level.Value.Source);
        Assert.Equal(ChargeState.Charging, level.Value.Charge);
        Assert.Null(level.Value.SampledAt);
        Assert.Equal(time.GetUtcNow(), level.EvidenceAt);
        time.Advance();
        battery.Failure = Failure.None;
        await monitor.RefreshAsync(true);
        var recovered = Assert.Single(monitor.Snapshot());
        Assert.Equal(61, recovered.Percent);
        Assert.Equal(Origin.Gatt, Assert.Single(recovered.Active.Current).Value.Source);
        Assert.Equal(Failure.None, recovered.Active.DirectReadError);
    }

    [Theory]
    [InlineData(Failure.Unsupported, DeviceKind.Headset)]
    [InlineData(Failure.AccessDenied, DeviceKind.Headset)]
    [InlineData(Failure.AccessDenied, DeviceKind.Keyboard)]
    [InlineData(Failure.AccessDenied, DeviceKind.Mouse)]
    public async Task FreshDisconnectCannotFallBackToAnOlderWindowsLevel(Failure failure, DeviceKind kind)
    {
        var service = new BatteryService(time) { Failure = failure, FailedState = LinkState.Offline };
        var endpoint = new Endpoint(new("gone", LinkKind.BluetoothLE), "fixture", kind,
            LinkState.Online, SystemPercent: 63) { SystemCharging = true };
        await using var adapter = new BluetoothAdapter(time, service);
        var result = await adapter.ReadFreshAsync(endpoint, CancellationToken.None);
        Assert.Equal(LinkState.Offline, result.State);
        Assert.Empty(result.Cells);
        Assert.Equal(1, service.Reads);
    }

    [Fact]
    public async Task HeadsetChecksBasOncePerConnectionEvenWhenWindowsReportsAnAggregate()
    {
        var battery = new BatteryService(time) { Failure = Failure.Unsupported };
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset,
            LinkState.Online, SystemPercent: 67);
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(67, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(1, battery.Reads);
        inventory.Items = [device with { SystemPercent = 66 }];
        await monitor.RefreshAsync();
        Assert.Equal(1, battery.Reads);
        inventory.Items = [device with { Connection = LinkState.Offline }];
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(1, battery.Reads);
        battery.Failure = Failure.None;
        inventory.Items = [device with { SystemPercent = 65 }];
        time.Advance();
        await monitor.RefreshAsync();
        Assert.Equal(2, battery.Reads);
        Assert.Equal(61, Assert.Single(monitor.Snapshot()).Percent);
    }

    private sealed class BatteryService(Clock time) : IBatteryService, IFirmwareReader
    {
        public int Reads, Watches, Details;
        public int Level { get; set; } = 61;
        public Task<string?> ReadFirmwareAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Details++;
            if (Failure != Failure.None) throw new DeviceException(Failure);
            return Task.FromResult<string?>("test-only");
        }
        public Failure Failure { get; set; }
        public LinkState FailedState { get; init; } = LinkState.Online;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Failure == Failure.None ? Observation.Report(time.Cell(Level, source: Origin.Gatt)) :
                Observation.Fault(Failure, FailedState));
        }
        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
            CancellationToken cancellationToken)
        {
            Watches++;
            return ValueTask.FromResult<IAsyncDisposable?>(null);
        }
    }

    [Theory]
    [InlineData(0x43, ChargeState.Discharging, PowerSource.External)]
    [InlineData(0x63, ChargeState.NotCharging, PowerSource.External)]
    [InlineData(0x29, ChargeState.Charging, PowerSource.External)]
    [InlineData(0x41, ChargeState.Discharging, PowerSource.Battery)]
    [InlineData(0x15, ChargeState.Unknown, PowerSource.Unknown)]
    public void StandardStatusPreservesIndependentPowerFacts(byte flags, ChargeState charge, PowerSource power)
    {
        var cell = time.Cell(31, charge: ChargeState.Unknown, source: Origin.Gatt);
        var detailed = BatteryServiceCodec.WithStatus(cell, [7, flags, 0, 1, 0, 31, 0]);
        Assert.NotNull(detailed);
        Assert.Equal(charge, detailed.Charge);
        Assert.Equal(power, detailed.Power);
        Assert.Equal(31, detailed.Percent);
    }

    [Theory]
    [InlineData("00")]
    [InlineData("000000")]
    [InlineData("000700")]
    [InlineData("800100")]
    [InlineData("000180")]
    [InlineData("04010003")]
    [InlineData("04010008")]
    [InlineData("01010001")]
    [InlineData("02010015")]
    [InlineData("0201001F00")]
    public void InvalidOrContradictoryStatusIsRejected(string hex) =>
        Assert.Null(BatteryServiceCodec.WithStatus(time.Cell(31), Convert.FromHexString(hex)));

    [Fact]
    public void OnlySelfContainedStatusNotificationsMayUpdateThePercentage()
    {
        var now = time.GetUtcNow();
        Assert.Null(BatteryServiceCodec.ParseStatus([0, 0x29, 0], Cell.Main, now));
        Assert.Null(BatteryServiceCodec.ParseStatus([1, 0x29, 0, 0x0d, 1], Cell.Main, now));
        Assert.Null(BatteryServiceCodec.ParseStatus([3, 0x29, 0, 0x0d], Cell.Main, now));
        Assert.Null(BatteryServiceCodec.ParseStatus([2, 0x29, 0, 101], Cell.Main, now));
        Assert.Null(BatteryServiceCodec.ParseStatus([3, 0x29, 0, 0x0d, 1, 50], "right", now, BatteryPosition.Right));
        var level = BatteryServiceCodec.ParseStatus([3, 0x29, 0, 0x0d, 1, 73], "left", now, BatteryPosition.Left);
        Assert.Equal(73, level?.Percent);
        Assert.Equal(ChargeState.Charging, level?.Charge);
        Assert.Equal(PowerSource.External, level?.Power);
        Assert.Equal(0, BatteryServiceCodec.ParseStatus([2, 0x41, 0, 0], Cell.Main, now)?.Percent);
        Assert.Equal(100, BatteryServiceCodec.ParseStatus([2, 0x41, 0, 100], Cell.Main, now)?.Percent);
    }

    [Fact]
    public void FirmwareRevisionRequiresBoundedWellFormedUtf8()
    {
        Assert.Equal("v1.2.7", FirmwareRevision.Decode("v1.2.7\0"u8));
        Assert.Null(FirmwareRevision.Decode([0xff, 0xc3]));
        Assert.Null(FirmwareRevision.Decode("1.0\n5"u8));
        Assert.Null(FirmwareRevision.Decode(new byte[129]));
        Assert.Null(FirmwareRevision.Decode("   "u8));
    }

    [Fact]
    public async Task FirmwareCommandCannotFollowAReplacementOnTheSameBluetoothPath()
    {
        var battery = new BatteryService(time);
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "keyboard", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 67);
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time);
        await monitor.RefreshAsync();
        var original = Assert.Single(monitor.Snapshot()).Active;
        inventory.Remove(new(device.BusId));
        await monitor.RefreshAsync();
        var current = Assert.Single(monitor.Snapshot()).Active;
        Assert.False(current.SameConnection(original));
        // A reconnect verifies the old Windows property against the live GATT service.
        Assert.Equal(67, original.Percent);
        Assert.Equal(battery.Level, current.Percent);
        Assert.Equal(Origin.Gatt, current.DisplayReading?.Value.Source);
        Assert.Equal(Failure.Disconnected, await monitor.ReadFeaturesAsync(original));
        Assert.Equal(0, battery.Details);
        Assert.Equal(Failure.None, await monitor.ReadFeaturesAsync(current));
        Assert.Equal(1, battery.Details);
        Assert.Equal(current.Percent, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task FirmwareIsOptInAndNeverSurvivesSessionOrCorruptsBattery()
    {
        var battery = new BatteryService(time);
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "键盘", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 67);
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(0, battery.Details);
        Assert.Equal(Failure.None, await monitor.ReadFeaturesAsync(device.Id));
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal("test-only", card.Active.Features?.Firmware);
        Assert.Equal(67, card.Percent);
        battery.Failure = Failure.AccessDenied;
        Assert.Equal(Failure.AccessDenied, await monitor.ReadFeaturesAsync(device.Id));
        Assert.Equal(67, Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [device with { Connection = LinkState.Offline }];
        await monitor.RefreshAsync();
        Assert.Null(Assert.Single(monitor.Snapshot()).Active.Features);
        Assert.Equal(Failure.Disconnected, await monitor.ReadFeaturesAsync(device.Id));
        Assert.Equal(2, battery.Details);
    }

    [Fact]
    public async Task ReadsWindowsFirstThenUsesBasOnRequestNeverOnOfflinePeers()
    {
        var battery = new BatteryService(time);
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "键盘", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 67);
        var inventory = new Inventory(device);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(67, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(0, battery.Reads);
        Assert.Equal(1, battery.Watches);
        await monitor.RefreshAsync(force: true);
        Assert.Equal(61, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(1, battery.Reads);
        inventory.Items = [device with { Connection = LinkState.Offline }];
        await monitor.RefreshAsync(true);
        Assert.Equal(1, battery.Reads);
        Assert.Equal(1, battery.Watches);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task ReconnectingAtTheOfflineValueMustWaitForANewWindowsReport()
    {
        var offline = new Endpoint(new("radio", LinkKind.Bluetooth), "模拟耳机", DeviceKind.Headset,
            LinkState.Offline, SystemPercent: 60);
        var inventory = new Inventory(offline);
        var adapter = new BluetoothAdapter(time);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), time);
        await monitor.RefreshAsync();
        var online = offline with { Connection = LinkState.Online };
        inventory.Items = [online];
        time.Advance();
        await monitor.RefreshAsync();
        var previous = Assert.Single(monitor.Snapshot());
        Assert.Equal(LinkState.Online, previous.Active.State);
        Assert.Equal(Failure.Cached, previous.Active.Error);
        Assert.Null(previous.Percent);
        Assert.Null(previous.Active.LastSuccess);
        Assert.Equal(60, Assert.Single(previous.Active.Last).Value.Percent);
        Assert.Null(DeviceLayout.TrayCard(monitor.Snapshot()));
        await monitor.RefreshAsync(true);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        inventory.Items = [online with { SystemPercent = 100 }];
        time.Advance();
        await monitor.RefreshAsync();
        var refreshed = Assert.Single(monitor.Snapshot());
        Assert.Equal(100, refreshed.Percent);
        Assert.Equal(time.GetUtcNow(), refreshed.Active.LastSuccess);
        Assert.Null(Assert.Single(refreshed.Active.Current).Value.SampledAt);
        inventory.Items = [online];
        time.Advance();
        await monitor.RefreshAsync();
        Assert.Equal(60, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData(DeviceKind.Keyboard, 15)]
    [InlineData(DeviceKind.Headset, 3)]
    public async Task DirectDisconnectProtectsLaterPollsAndRestartsUntilFreshEvidence(DeviceKind kind, int interval)
    {
        var endpoint = new Endpoint(new("race", LinkKind.BluetoothLE), "fixture", kind,
            LinkState.Online, SystemPercent: 9) { SystemCharging = false };
        var service = new BatteryService(time) { Failure = Failure.Disconnected, Level = 9 };
        var notices = new Notifications();
        Preferences saved;
        await using (var monitor = new DeviceMonitor(new Inventory(endpoint), [new BluetoothAdapter(time, service)], new(), time))
        {
            await monitor.RefreshAsync(true);
            Assert.Equal(LinkState.Offline, Assert.Single(monitor.Snapshot()).Active.State);
            Assert.False(monitor.HasDueReads());
            time.Advance(interval);
            Assert.True(monitor.HasDueReads());
            await monitor.RefreshAsync();
            Assert.Null(Assert.Single(monitor.ReviewReminders(notices).Cards).Percent);
            Assert.Equal(2, service.Reads);
            time.Advance(interval);
            Assert.False(monitor.HasDueReads());
            time.Advance(interval);
            service.Failure = Failure.Unsupported;
            await monitor.RefreshAsync();
            var cached = Assert.Single(monitor.ReviewReminders(notices).Cards);
            Assert.Equal(Failure.Cached, cached.Active.Error);
            Assert.Null(cached.Percent);
            saved = monitor.Settings;
            Assert.Equal(9, saved.OfflineLevels[endpoint.Id]);
        }
        await using var restarted = new DeviceMonitor(new Inventory(endpoint), [new BluetoothAdapter(time, service)], saved, time);
        await restarted.RefreshAsync();
        Assert.Null(Assert.Single(restarted.ReviewReminders(notices).Cards).Percent);
        Assert.Empty(notices.Sent);
        service.Failure = Failure.None;
        time.Advance();
        await restarted.RefreshAsync(true);
        var connected = Assert.Single(restarted.Snapshot());
        Assert.Equal(9, connected.Percent);
        Assert.Equal(Origin.Gatt, connected.ConfirmedBattery?.Source);
        Assert.Empty(restarted.Settings.OfflineLevels);
    }

    [Fact]
    public async Task ARemovalEventAndRestartCannotLendAnOldWindowsPropertyToANewSession()
    {
        var ep = new Endpoint(new("peer", LinkKind.Bluetooth), "同款", DeviceKind.Headset, LinkState.Online, SystemPercent: 15);
        var inventory = new Inventory(ep);
        Preferences saved;
        var previous = time.GetUtcNow();
        await using (var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time)], new(), time))
        {
            await monitor.RefreshAsync();
            Assert.Equal(15, Assert.Single(monitor.Snapshot()).Percent);
            inventory.Remove(new DeviceRemoval(ep.BusId));
            time.Advance();
            await monitor.RefreshAsync(true);
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
            saved = monitor.Settings;
        }
        time.Advance();
        var restart = new Inventory(ep);
        await using var resumed = new DeviceMonitor(restart, [new BluetoothAdapter(time)], saved, time);
        await resumed.RefreshAsync();
        var cached = Assert.Single(resumed.Snapshot());
        Assert.Equal(previous, cached.Active.LastSuccess);
        Assert.Equal(Failure.Cached, cached.Active.Error);
        Assert.Null(cached.Percent);
        restart.Items = [ep with { SystemPercent = 0 }];
        await resumed.RefreshAsync();
        Assert.Equal(0, Assert.Single(resumed.Snapshot()).Percent);
        Assert.Empty(resumed.Settings.OfflineLevels);
    }

    [Fact]
    public async Task BleConfirmsAnUnchangedZeroOnlyWhileOnline()
    {
        var ep = new Endpoint(new("keyboard", LinkKind.BluetoothLE), "模拟键盘", DeviceKind.Keyboard,
            LinkState.Offline, SystemPercent: 0);
        var inventory = new Inventory(ep);
        var service = new BatteryService(time) { Level = 0 };
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, service)], new(), time);
        int saves = 0;
        monitor.SaveRequested += _ => saves++;
        await monitor.RefreshAsync();
        await monitor.RefreshAsync(true);
        Assert.Equal(1, saves);
        Assert.Equal(0, service.Reads);
        Assert.Equal(0, service.Watches);
        inventory.Items = [ep with { Connection = LinkState.Online }];
        await monitor.RefreshAsync();
        var cell = Assert.Single(Assert.Single(monitor.Snapshot()).Active.Current);
        Assert.Equal(0, cell.Value.Percent);
        Assert.Equal(Origin.Gatt, cell.Value.Source);
        Assert.Equal(1, service.Reads);
        Assert.Equal(1, service.Watches);
        Assert.Empty(monitor.Settings.OfflineLevels);
    }

    [Fact]
    public async Task AnOfflineChangeDoesNotReplaceTheLastReadingOrBlockAnActualLevelTransition()
    {
        var ep = new Endpoint(new("bt", LinkKind.Bluetooth), "模拟设备", DeviceKind.Other, LinkState.Online, SystemPercent: 58);
        var inventory = new Inventory(ep);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time)], new(), time);
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.Snapshot()).Active.LastSuccess;
        time.Advance();
        inventory.Items = [ep with { Connection = LinkState.Offline, SystemPercent = 12 }];
        await monitor.RefreshAsync();
        time.Advance();
        inventory.Items = [ep with { SystemPercent = 12 }];
        await monitor.RefreshAsync();
        var cached = Assert.Single(monitor.Snapshot());
        Assert.Null(cached.Percent);
        Assert.Equal(first, cached.Active.LastSuccess);
        Assert.Equal(58, Assert.Single(cached.Active.Last).Value.Percent);
        time.Advance();
        inventory.Items = [ep];
        await monitor.RefreshAsync();
        Assert.Equal(time.GetUtcNow(), Assert.Single(monitor.Snapshot()).Active.LastSuccess);
        Assert.Empty(monitor.Settings.OfflineLevels);
    }

    [Theory]
    [InlineData(Failure.Unsupported)]
    [InlineData(Failure.AccessDenied)]
    public async Task UnavailableBatteryServiceDoesNotRenewOldCache(Failure failure)
    {
        var battery = new BatteryService(time) { Failure = failure };
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "键盘", DeviceKind.Keyboard,
            LinkState.Online, SystemPercent: 65);
        await using var monitor = new DeviceMonitor(new Inventory(device), [new BluetoothAdapter(time, battery)], new(), time);
        await monitor.RefreshAsync();
        time.Advance(36);
        await monitor.RefreshAsync();
        Assert.Equal(1, battery.Reads);
        Assert.True(Assert.Single(monitor.Snapshot()).Active.Stale);
    }

    [Fact]
    public async Task DeniedServiceCannotReviveAnOfflineLevelOrNotifyOnReconnection()
    {
        var service = new BatteryService(time) { Failure = Failure.AccessDenied };
        var device = new Endpoint(new("ble", LinkKind.BluetoothLE), "fixture", DeviceKind.Keyboard, LinkState.Offline, SystemPercent: 7);
        var inventory = new Inventory(device);
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, service)], new(), time);
        await monitor.RefreshAsync();
        time.Advance();
        inventory.Items = [device with { Connection = LinkState.Online }];
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards);
        Assert.Equal(Failure.Cached, card.Active.Error);
        Assert.Null(card.Percent);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public async Task AnUnchangedPropertyMustNotReplaceADirectReadingWithFreshEvidence()
    {
        var battery = new BatteryService(time) { Failure = Failure.Unsupported };
        var device = new Endpoint(new("peer", LinkKind.BluetoothLE), "fixture", DeviceKind.Headset,
            LinkState.Online, SystemPercent: 75);
        var inventory = new Inventory(device);
        Preferences saved;
        await using (var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time))
        {
            await monitor.RefreshAsync();
            Assert.Equal(75, Assert.Single(monitor.Snapshot()).Percent);
            battery.Failure = Failure.None;
            time.Advance();
            await monitor.RefreshAsync(true);
            Assert.Equal(61, Assert.Single(monitor.Snapshot()).Percent);
            saved = monitor.Settings;
        }
        time.Advance(20);
        battery.Failure = Failure.Unsupported;
        await using var restored = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], saved, time);
        await restored.RefreshAsync();
        var stale = Assert.Single(restored.Snapshot());
        Assert.Null(stale.Percent);
        Assert.True(stale.Active.Stale);
        Assert.Equal(61, Assert.Single(stale.Active.Last).Value.Percent);
        Assert.Equal(saved.Last[device.Id][0].EvidenceAt, stale.Active.LastSuccess);
        inventory.Items = [device with { SystemPercent = 58 }];
        time.Advance();
        await restored.RefreshAsync();
        var current = Assert.Single(restored.Snapshot());
        Assert.Equal(58, current.Percent);
        Assert.Null(Assert.Single(current.Active.Current).Value.SampledAt);
    }

    [Fact]
    public void SwitchingToSeparateBatteriesRemovesTheAggregateFromScoring()
    {
        var device = new Endpoint(new("test", LinkKind.BluetoothLE), "耳机", DeviceKind.Headset, LinkState.Online);
        var samples = new Telemetry();
        samples.Apply(Observation.Report(time.Cell(5, source: Origin.Windows)), time.GetUtcNow());
        time.Advance();
        samples.Apply(Observation.Report(time.Cell(65, "bas-0010", source: Origin.Gatt),
            time.Cell(73, "bas-0020", source: Origin.Gatt)), time.GetUtcNow());
        var view = samples.View(device, false, time.GetUtcNow());
        Assert.Equal(65, view.Percent);
        Assert.Equal(2, view.Current.Count);
        Assert.Equal(3, view.Last.Count);
    }
}
