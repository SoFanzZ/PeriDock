using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class EarbudBroadcastTests
{
    private readonly Clock time = new();
    private static readonly Endpoint Headset = new Endpoint(new("fake", LinkKind.Bluetooth),
        "自定义耳机名称", DeviceKind.Headset, LinkState.Online) { RadioHint = new string('A', 32) };

    private static byte[] Apple(ushort product, byte side, byte levels, byte power)
    {
        var bytes = new byte[27];
        bytes[0] = 7;
        bytes[1] = 25;
        bytes[2] = 1;
        bytes[3] = (byte)product;
        bytes[4] = (byte)(product >> 8);
        bytes[5] = side;
        bytes[6] = levels;
        bytes[7] = power;
        return bytes;
    }

    [Theory]
    [InlineData(0x200e, 0)]
    [InlineData(0x2014, 32)]
    [InlineData(0x2024, 0)]
    [InlineData(0x2027, 32)]
    [InlineData(0x2012, 32)]
    [InlineData(0x201d, 0)]
    public void KnownAppleEarbudsMapChargingWithTheTransmittingSide(int pid, int side)
    {
        var data = Apple((ushort)pid, (byte)side, 0x58, 0x59);
        var report = EarbudBroadcast.Apple([0x10, 1, 0x23, .. data], time.GetUtcNow())!;
        var signal = report.Signal(false);
        Assert.False(signal.Verified);
        Assert.True(signal.Approximate);
        Assert.Equal(EarbudModels.Name((ushort)pid), signal.Model);
        Assert.Equal([BatteryPosition.Left, BatteryPosition.Right, BatteryPosition.Case], signal.Cells.Select(c => c.Position));
        Assert.Equal(side == 32 ? 80 : 50, signal.Cells[0].Percent);
        Assert.Equal(side == 32 ? 50 : 80, signal.Cells[1].Percent);
        Assert.Equal(90, signal.Cells[2].Percent);
        Assert.Equal(ChargeState.Charging, signal.Cells[side == 32 ? 0 : 1].Charge);
        Assert.Equal(ChargeState.NotCharging, signal.Cells[side == 32 ? 1 : 0].Charge);
        Assert.Equal(ChargeState.Charging, signal.Cells[2].Charge);
        Assert.All(signal.Cells, c => Assert.True(c.IsValid && c.Source == Origin.BluetoothAdvert));
    }

    [Theory]
    [InlineData(0x200a, 4, 16)]
    [InlineData(0x201f, 64, 32)]
    [InlineData(0x200d, 4, 16)]
    [InlineData(0x2017, 4, 16)]
    public void SingleBatteryHeadphonesNeverGainPhantomZeroBuds(int model, int level, int power)
    {
        var report = EarbudBroadcast.Apple(Apple((ushort)model, 0, (byte)level, (byte)power), time.GetUtcNow())!;
        var cell = Assert.Single(report.Cells);
        Assert.Equal(BatteryPosition.Main, cell.Position);
        Assert.Equal(40, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
    }

    [Fact]
    public void RejectMalformedUnknownAmbiguousAndPairingFramesAndOmitUnknownParts()
    {
        var now = time.GetUtcNow();
        byte[] packet = Apple(0x2014, 0x20, 0x6f, 0x4f);
        var right = Assert.Single(EarbudBroadcast.Apple(packet, now)!.Cells);
        Assert.Equal(BatteryPosition.Right, right.Position);
        Assert.Equal(60, right.Percent);
        for (int i = 0; i < packet.Length; i++) Assert.Null(EarbudBroadcast.Apple(packet.AsSpan(0, i), now));
        Assert.Null(EarbudBroadcast.Apple([.. packet, .. packet], now));
        Assert.Null(EarbudBroadcast.Apple([.. packet, 8, 6, 1], now));
        Assert.Null(EarbudBroadcast.Apple(Apple(0x20ff, 0, 0x55, 0), now));
        Assert.Null(EarbudBroadcast.Apple(Apple(0x200a, 0, 0x55 + 1, 0), now));
        Assert.Null(EarbudBroadcast.Apple(Apple(0x2014, 0, 0xff, 0x7f), now));
        packet[2] = 0;
        Assert.Null(EarbudBroadcast.Apple(packet, now));
    }

    private static byte[] Fast(byte type = 0x33) =>
        [0x2c, 0xfe, 0, 0x42, 12, 13, 14, 15, 0x21, 1, 2, type, 0x80 | 39, 100, 0x7f];

    [Theory]
    [InlineData(0x33)]
    [InlineData(0x34)]
    public void GoogleServiceDataUsesRealPercentagesAndIndependentPowerBits(int type)
    {
        byte[] data = Fast((byte)type);
        var signal = EarbudBroadcast.FastPair(data, time.GetUtcNow())!.Signal(true);
        Assert.False(signal.Approximate);
        Assert.Equal([39, 100], signal.Cells.Select(c => c.Percent!.Value));
        Assert.Equal([ChargeState.Charging, ChargeState.NotCharging], signal.Cells.Select(c => c.Charge));
        data[^3] = 0xff;
        data[^2] = 0x7f;
        data[^1] = 0;
        var only = Assert.Single(EarbudBroadcast.FastPair(data, time.GetUtcNow())!.Cells);
        Assert.Equal(BatteryPosition.Case, only.Position);
        Assert.Equal(0, only.Percent);
    }

    [Fact]
    public void FastPairRequiresQualifiedServiceAndOnlyOneCompleteBatterySection()
    {
        var now = time.GetUtcNow();
        var data = Fast();
        for (int i = 0; i < data.Length; i++) Assert.Null(EarbudBroadcast.FastPair(data.AsSpan(0, i), now));
        Assert.Null(EarbudBroadcast.FastPair([.. data, 0x34, 12, 13, 14], now));
        Assert.Null(EarbudBroadcast.FastPair([.. data, 0x31, 12], now));
        Assert.Null(EarbudBroadcast.FastPair([0x2c, 0xfe, 0, 0x13, 44], now));
        Assert.Null(EarbudBroadcast.FastPair([0x2c, 0xfe, 0, 0x23, 44, 55, 0x31], now));
        Assert.Null(EarbudBroadcast.FastPair([0x2c, 0xfe, 0, 0x20, 1, 2, 0x23, 44, 55], now));
        foreach (var (i, b) in new[] { (0, 0), (1, 0), (2, 1), (3, 0x45), (8, 0x23), (11, 0x23), (12, 101) })
        {
            byte[] invalid = [.. data];
            invalid[i] = (byte)b;
            Assert.Null(EarbudBroadcast.FastPair(invalid, now));
        }
    }

    [Theory]
    [InlineData(0x23)]
    [InlineData(0x24)]
    [InlineData(0x33)]
    [InlineData(0x34)]
    public void CompactFastPairPreservesTheSidesAndNeverInventsAChargingCase(byte type)
    {
        var at = time.GetUtcNow();
        byte[] fields = type >> 4 == 3 ? [85, 0x80 | 80, 0x7f] : [85, 0x80 | 80];
        byte[] packet = [0x2c, 0xfe, 0, type, .. fields];
        var cells = EarbudBroadcast.FastPair(packet, at)!.Cells;
        Assert.Equal([BatteryPosition.Left, BatteryPosition.Right], cells.Select(c => c.Position));
        Assert.Equal([85, 80], cells.Select(c => c.Percent!.Value));
        Assert.Equal(ChargeState.Charging, cells[1].Charge);
        Assert.Null(EarbudBroadcast.FastPair(packet.AsSpan(0, packet.Length - 1), at));
        Assert.Null(EarbudBroadcast.FastPair([.. packet, type, .. fields], at));
        Assert.Null(EarbudBroadcast.FastPair([0x2c, 0xfe, 0, 0x23, 0xff, 0x7f], at));
    }

    private sealed class Source : IEarbudBatterySource
    {
        public int Reads;
        public Failure Error;
        public EarbudSignal? Value;
        public Task<EarbudSignal?> ReadAsync(Endpoint endpoint, CancellationToken token)
        {
            Reads++;
            if (Error != Failure.None) throw new DeviceException(Error);
            return Task.FromResult(Value);
        }
    }

    private sealed class Bas(Observation value, Action? reading = null) : IBatteryService
    {
        public Action<Observation>? Push;
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            reading?.Invoke();
            return Task.FromResult(value);
        }
        private sealed class Lease : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
        public ValueTask<IAsyncDisposable?> SubscribeAsync(Endpoint endpoint, Action<Observation> update,
            CancellationToken cancellationToken)
        {
            Push = update;
            return ValueTask.FromResult<IAsyncDisposable?>(new Lease());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingOrDeferredBroadcastStillAllowsANotificationOnlyBatteryService(bool slow)
    {
        var le = Headset with { Key = new("fake", LinkKind.BluetoothLE) };
        var service = new Bas(Observation.Fault(Failure.Unsupported, LinkState.Online),
            () => { if (slow) time.AdvanceSeconds(3); });
        var source = new Source();
        await using var monitor = new DeviceMonitor(new Inventory(le),
            [new BluetoothAdapter(time, service, source)], new(), time);
        await monitor.RefreshAsync();
        Assert.Equal(slow ? 0 : 1, source.Reads);
        Assert.Equal(Failure.Unavailable, Assert.Single(monitor.Snapshot()).Active.Error);
        Assert.NotNull(service.Push);
        time.AdvanceSeconds(5);
        service.Push(Observation.Report(time.Cell(48, source: Origin.Gatt)));
        Assert.Equal(48, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task AConflictingProductCannotBecomeAnEstimateOrAVerifiedReading()
    {
        var source = new Source();
        var product = Headset with { AppleModel = 0x2014 };
        await using var adapter = new BluetoothAdapter(time, null, source);
        foreach (bool verified in new[] { true, false })
        {
            source.Value = EarbudBroadcast.Apple(Apple(0x2024, 0, 0x58, 0x59), time.GetUtcNow())!.Signal(verified);
            var observation = await adapter.ReadAsync(product, default);
            Assert.Empty(observation.Cells);
            Assert.Null(observation.NearbyEarbuds);
            Assert.Equal(Failure.InvalidReport, observation.Error);
        }
    }

    [Fact]
    public async Task NearbyEstimatesNeverPersistChangeBatteryStateOrTriggerAlerts()
    {
        var packet = Fast();
        packet[^3] = 5;
        var source = new Source { Value = EarbudBroadcast.FastPair(packet, time.GetUtcNow())!.Signal(false) };
        var inventory = new Inventory(Headset);
        var alerts = new Notifications();
        var history = new BatteryHistory(null, time.GetUtcNow());
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, null, source)], new(), time);
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.ReviewReminders(alerts).Cards);
        Assert.NotNull(card.Active.NearbyEarbuds);
        Assert.Null(card.Percent);
        Assert.Empty(card.Active.Last);
        Assert.Empty(card.Active.Current);
        Assert.Empty(alerts.Sent);
        Assert.False(history.Observe([card], time.GetUtcNow()));
        Assert.Empty(history.Snapshot().Series);
        Assert.Empty(monitor.Settings.Last);
        Assert.DoesNotContain("NearbyEarbuds", System.Text.Json.JsonSerializer.Serialize(card.Active));
        source.Error = Failure.Pending;
        time.AdvanceSeconds(10);
        await monitor.RefreshAsync(true);
        Assert.NotNull(Assert.Single(monitor.Snapshot()).Active.NearbyEarbuds);
        inventory.Items = [Headset with { RadioHint = new string('B', 32) }];
        await monitor.RefreshAsync(true);
        Assert.Null(Assert.Single(monitor.Snapshot()).Active.NearbyEarbuds);
    }

    [Fact]
    public async Task ASecondConnectedPairRevokesTheOldPreviewEvenAfterItLeaves()
    {
        var source = new Source { Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(false) };
        var inventory = new Inventory(Headset);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, null, source)], new(), time);
        await monitor.RefreshAsync();
        DeviceCard Original() => Assert.Single(monitor.Snapshot(), c => c.Device.Id == Headset.Id);
        Assert.NotNull(Original().Active.NearbyEarbuds);
        var peer = Headset with { Key = new("peer", LinkKind.Bluetooth), RadioHint = new string('B', 32),
            SystemPercent = 48 };
        inventory.Items = [Headset, peer];
        await monitor.RefreshAsync();
        Assert.Null(Original().Active.NearbyEarbuds);
        Assert.Equal(48, Assert.Single(monitor.Snapshot(), c => c.Device.Id == peer.Id).Percent);
        await monitor.RefreshAsync(true);
        Assert.Null(Original().Active.NearbyEarbuds);
        inventory.Items = [Headset];
        await monitor.RefreshAsync();
        Assert.Null(Original().Active.NearbyEarbuds);
        time.AdvanceSeconds(50);
        source.Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(false);
        await monitor.RefreshAsync(true);
        Assert.NotNull(Original().Active.NearbyEarbuds);
    }

    [Fact]
    public async Task NearbyEstimateUsesElapsedTimeAndCannotSurviveAnInvalidationOrTrustedReading()
    {
        var source = new Source();
        await using var adapter = new BluetoothAdapter(time, null, source);
        var telemetry = new Telemetry(time: time);
        async Task Estimate()
        {
            source.Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(false);
            var result = await adapter.ReadAsync(Headset, default);
            Assert.False(telemetry.Apply(result, time.GetUtcNow()));
            Assert.NotNull(telemetry.View(Headset, false, time.GetUtcNow()).NearbyEarbuds);
        }
        await Estimate();
        time.AdvanceSeconds(121);
        time.AdjustClock(-2);
        Assert.Null(telemetry.View(Headset, false, time.GetUtcNow()).NearbyEarbuds);
        await Estimate();
        telemetry.Invalidate(LinkState.Offline, Failure.Disconnected);
        Assert.Null(telemetry.View(Headset, false, time.GetUtcNow()).NearbyEarbuds);
        await Estimate();
        Assert.True(telemetry.Apply(Observation.Report(time.Cell(60, source: Origin.Gatt)), time.GetUtcNow()));
        Assert.Null(telemetry.View(Headset, false, time.GetUtcNow()).NearbyEarbuds);
    }

    [Fact]
    public async Task PassiveClassicScannerRechecksOnceAfterAMissAndDoesNotDisableNormalBackoff()
    {
        var source = new Source();
        await using var monitor = new DeviceMonitor(new Inventory(Headset),
            [new BluetoothAdapter(time, null, source)], new(), time);
        await monitor.RefreshAsync();
        time.AdvanceSeconds(89);
        await monitor.RefreshAsync();
        Assert.Equal(1, source.Reads);
        time.AdvanceSeconds(1);
        await monitor.RefreshAsync();
        Assert.Equal(2, source.Reads);
        time.AdvanceSeconds(120);
        await monitor.RefreshAsync();
        Assert.Equal(2, source.Reads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpiredClassicWindowsLevelCanYieldToPassiveListeningWithoutRenewingItsAge(bool verified)
    {
        var device = Headset with { SystemPercent = 87 };
        var inventory = new Inventory(device);
        var first = time.GetUtcNow();
        var source = new Source();
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, null, source)], new(), time);
        for (int i = 0; i < 4; i++)
        {
            await monitor.RefreshAsync();
            var card = Assert.Single(monitor.Snapshot());
            Assert.Equal(87, card.Percent);
            Assert.Equal(first, card.Active.LastSuccess);
            Assert.Equal(0, source.Reads);
            Assert.False(monitor.RequestVisibleLinkChecks());
            time.Advance(3);
        }
        var sampleTime = time.GetUtcNow();
        source.Value = EarbudBroadcast.FastPair(Fast(), sampleTime)!.Signal(verified);
        await monitor.RefreshAsync();
        Assert.Equal(1, source.Reads);
        void CheckReading()
        {
            var channel = Assert.Single(monitor.Snapshot()).Active;
            Assert.Equal(verified, channel.NearbyEarbuds == null);
            Assert.Equal(verified ? 39 : null, channel.Percent);
            Assert.Equal(verified ? sampleTime : first, channel.LastSuccess);
            Assert.Equal(first, Assert.Single(channel.Last, s => s.Value.Source == Origin.Windows).EvidenceAt);
            Assert.All(channel.Current, s => Assert.Equal(Origin.BluetoothAdvert, s.Value.Source));
        }
        CheckReading();
        time.AdvanceSeconds(5);
        source.Error = Failure.Pending;
        await monitor.RefreshAsync(true);
        CheckReading();
        Assert.Equal(2, source.Reads);
        inventory.Items = [device with { SystemPercent = 86 }];
        await monitor.RefreshAsync();
        var updated = Assert.Single(monitor.Snapshot());
        Assert.Equal(86, updated.Percent);
        Assert.Null(updated.Active.NearbyEarbuds);
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task StaleWindowsPreviewIsDiscardedAsSoonAsThePropertyChanges()
    {
        var device = Headset with { SystemPercent = 76 };
        var source = new Source { Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(false) };
        await using var adapter = new BluetoothAdapter(time, null, source);
        var telemetry = new Telemetry(time: time);
        var estimate = await adapter.ReadAsync(Headset, default);
        telemetry.Apply(estimate, time.GetUtcNow(), device.SystemPercent);
        Assert.NotNull(telemetry.View(device, false, time.GetUtcNow()).NearbyEarbuds);
        Assert.Null(telemetry.View(device with { SystemPercent = 75 }, false, time.GetUtcNow()).NearbyEarbuds);
        Assert.Null(telemetry.View(device, false, time.GetUtcNow()).NearbyEarbuds);
    }

    [Fact]
    public async Task RestoredStaleWindowsEvidenceCannotBeRenewedByClockRollbackOrAnUnverifiedPacket()
    {
        var device = Headset with { SystemPercent = 76 };
        var original = time.GetUtcNow();
        var prefs = new Preferences { Last = { [device.Id] = [new(time.Cell(76, source: Origin.Windows), original)] } };
        time.Advance(12);
        var source = new Source();
        await using var monitor = new DeviceMonitor(new Inventory(device), [new BluetoothAdapter(time, null, source)], prefs, time);
        await monitor.RefreshAsync();
        Assert.Equal(1, source.Reads);
        time.AdjustClock(-10);
        source.Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(false);
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(2, source.Reads);
        Assert.NotNull(card.Active.NearbyEarbuds);
        Assert.Null(card.Percent);
        Assert.Equal(original, card.Active.LastSuccess);
    }

    [Fact]
    public async Task AnOfflineCacheCanBeReplacedByAnAddressedBroadcastWithoutResurrectingAfterRestart()
    {
        var device = Headset with { AppleModel = 0x200a, SystemPercent = 90 };
        var source = new Source { Value = EarbudBroadcast.Apple(Apple(0x200a, 0, 4, 16), time.GetUtcNow())!.Signal(true) };
        var settings = new Preferences { OfflineLevels = { [device.Id] = 90 } };
        await using (var first = new DeviceMonitor(new Inventory(device), [new BluetoothAdapter(time, null, source)], settings, time))
        {
            await first.RefreshAsync();
            Assert.Equal(40, Assert.Single(first.Snapshot()).Percent);
            settings = first.Settings;
            Assert.Equal(90, Assert.Single(settings.Last[device.Id]).SupersededWindowsPercent);
            Assert.Empty(settings.OfflineLevels);
        }
        source.Value = null;
        time.Advance();
        await using var monitor = new DeviceMonitor(new Inventory(device), [new BluetoothAdapter(time, null, source)], settings, time);
        await monitor.RefreshAsync();
        var restored = Assert.Single(monitor.Snapshot());
        Assert.Equal(2, source.Reads);
        Assert.Null(restored.Percent);
        Assert.Equal(40, Assert.Single(restored.Active.Last).Value.Percent);
    }

    [Fact]
    public async Task PanelCanExpediteOnlyAnEligiblePassiveMissAndRespectsItsOwnCooldown()
    {
        var source = new Source();
        await using var monitor = new DeviceMonitor(new Inventory(Headset),
            [new BluetoothAdapter(time, null, source)], new(), time);
        await monitor.RefreshAsync();
        time.AdvanceSeconds(59);
        Assert.False(monitor.RequestVisibleLinkChecks());
        time.AdvanceSeconds(1);
        monitor.Configure(Headset.Id, new(Hidden: true));
        Assert.False(monitor.RequestVisibleLinkChecks());
        monitor.Configure(Headset.Id, new());
        Assert.True(monitor.RequestVisibleLinkChecks());
        Assert.False(monitor.RequestVisibleLinkChecks());
        await monitor.RefreshAsync();
        Assert.Equal(2, source.Reads);
        time.Advance(4);
        Assert.False(monitor.RequestVisibleLinkChecks());
        time.Advance();
        Assert.True(monitor.RequestVisibleLinkChecks());
        source.Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(false);
        await monitor.RefreshAsync();
        Assert.NotNull(Assert.Single(monitor.Snapshot()).Active.NearbyEarbuds);
        Assert.Equal(3, source.Reads);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("preview")]
    [InlineData("service")]
    [InlineData("paused")]
    [InlineData("current")]
    public async Task OpeningThePanelCannotInterruptAServiceOrOverrideAReadingOrPermission(string reason)
    {
        var device = reason == "service" ? Headset with { Key = new("fake", LinkKind.BluetoothLE) } : Headset;
        var source = new Source();
        if (reason == "denied") source.Error = Failure.AccessDenied;
        if (reason is "preview" or "current")
            source.Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(reason == "current");
        await using var monitor = new DeviceMonitor(new Inventory(device),
            [new BluetoothAdapter(time, null, source)], new(), time);
        await monitor.RefreshAsync();
        if (reason == "paused") monitor.Configure(device.Id, new(Paused: true));
        time.Advance();
        Assert.False(monitor.RequestVisibleLinkChecks());
        Assert.Equal(1, source.Reads);
    }

    [Fact]
    public async Task FallbackNeverOverridesSystemBatteryDirectServiceOrPermissions()
    {
        var source = new Source { Value = EarbudBroadcast.FastPair(Fast(), time.GetUtcNow())!.Signal(true) };
        var direct = Observation.Report(time.Cell(42, source: Origin.Gatt));
        await using var adapter = new BluetoothAdapter(time, new Bas(direct), source);
        var le = Headset with { Key = new("fake", LinkKind.BluetoothLE) };
        Assert.Same(direct, await adapter.ReadAsync(le, default));
        Assert.Equal(0, Assert.Single((await adapter.ReadAsync(Headset with { SystemPercent = 0 }, default)).Cells).Percent);
        foreach (var d in new[] { Headset with { Connection = LinkState.Offline }, Headset with { RadioHint = null },
            Headset with { DiscoveryError = Failure.InvalidReport }, Headset with { PollSensitive = true },
            Headset with { Kind = DeviceKind.Keyboard }, Headset with { Kind = DeviceKind.Mouse } })
            Assert.Empty((await adapter.ReadAsync(d, default)).Cells);
        await using var denied = new BluetoothAdapter(time, new Bas(Observation.Fault(Failure.AccessDenied)), source);
        Assert.Equal(Failure.AccessDenied, (await denied.ReadAsync(le, default)).Error);
        Assert.Equal(0, source.Reads);
        await using var missing = new BluetoothAdapter(time, new Bas(Observation.Fault(Failure.Unsupported)), source);
        var report = await missing.ReadAsync(le, default);
        Assert.True(report.IsSnapshot);
        Assert.Equal(2, report.Cells.Count);
        Assert.Equal(1, source.Reads);
        source.Value = source.Value with { Verified = false };
        Assert.Equal(Failure.Unavailable, (await adapter.ReadAsync(Headset, default)).Error);
        source.Value = source.Value with { Verified = true };
        time.AdvanceSeconds(5);
        Assert.Equal(Failure.InvalidReport, (await adapter.ReadAsync(Headset, default)).Error);
        source.Error = Failure.Disconnected;
        var fault = await adapter.ReadAsync(Headset, default);
        Assert.Equal(Failure.Unavailable, fault.Error);
        Assert.Equal(LinkState.Online, fault.State);
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("radio")]
    [InlineData("model")]
    [InlineData("reconnect")]
    [InlineData("expired")]
    [InlineData("missing")]
    public async Task ADeferredScanCannotRepeatNotificationsRefreshEvidenceOrCarryOverToAnotherSession(string reason)
    {
        var packet = Fast();
        packet[^3] = 19;
        var source = new Source { Value = EarbudBroadcast.FastPair(packet, time.GetUtcNow())!.Signal(true) };
        var inventory = new Inventory(Headset);
        var alerts = new Notifications();
        var recorded = time.GetUtcNow();
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, null, source)], new(), time);
        await monitor.RefreshAsync();
        var initial = Assert.Single(monitor.ReviewReminders(alerts).Cards);
        Assert.Equal(19, initial.Percent);
        Assert.Single(alerts.Sent);
        source.Error = Failure.Pending;
        time.AdvanceSeconds(15);
        await monitor.RefreshAsync(true);
        var current = Assert.Single(monitor.ReviewReminders(alerts).Cards);
        Assert.Equal(initial.Percent, current.Percent);
        Assert.Equal(recorded, current.Active.LastSuccess);
        Assert.Equal(2, source.Reads);
        Assert.Single(alerts.Sent);
        time.AdvanceSeconds(10);
        switch (reason)
        {
            case "revoked": source.Error = Failure.AccessDenied; break;
            case "radio": inventory.Items = [Headset with { RadioHint = new string('B', 32) }]; break;
            case "model": inventory.Items = [Headset with { AppleModel = 0x200e }]; break;
            case "reconnect":
                inventory.Items = [Headset with { Connection = LinkState.Offline }];
                await monitor.RefreshAsync();
                inventory.Items = [Headset];
                break;
            case "expired": time.AdvanceSeconds(216); break;
            case "missing":
                source.Error = Failure.None;
                source.Value = null;
                break;
        }
        await monitor.RefreshAsync(true);
        var after = Assert.Single(monitor.ReviewReminders(alerts).Cards);
        Assert.Null(after.Percent);
        Assert.Empty(after.Active.Current);
        Assert.Single(alerts.Sent);
    }

    [Fact]
    public void BroadcastExpiryAndSourceChangesNeverResurrectAPreviousCaseOrGauge()
    {
        var book = new Telemetry(null, time);
        var packet = Fast();
        packet[^1] = 20;
        void Apply() => book.Apply(new Observation(LinkState.Online,
            EarbudBroadcast.FastPair(packet, time.GetUtcNow())!.Cells, IsSnapshot: true), time.GetUtcNow());
        ChannelView View() => book.View(Headset, false, time.GetUtcNow());
        Apply();
        var view = View();
        Assert.Equal(3, view.Current.Count);
        Assert.Equal(20, HeadsetLevels.From(new(Headset.Id, Headset.Name, new(), view, [view], false))!.Case!.Value.Percent);
        time.Advance();
        packet[^1] = 127;
        Apply();
        Assert.Equal(2, View().Current.Count);
        time.AdvanceSeconds(241);
        Assert.Empty(View().Current);
        time.AdjustClock(-1);
        Assert.Empty(View().Current);
        Apply();
        time.Advance();
        book.Apply(Observation.Report(time.Cell(80, source: Origin.Windows)), time.GetUtcNow());
        Assert.Equal(Origin.Windows, Assert.Single(View().Current).Value.Source);
        time.Advance();
        Apply();
        Assert.Equal(2, View().Current.Count);
        time.Advance();
        book.Apply(Observation.Report(time.Cell(23, "bud", source: Origin.Gatt)), time.GetUtcNow());
        Assert.Equal(Origin.Gatt, Assert.Single(View().Current).Value.Source);
        time.Advance();
        Apply();
        book.Apply(Observation.Fault(Failure.AccessDenied, LinkState.Online), time.GetUtcNow());
        Assert.Empty(View().Current);
        time.Advance();
        Apply();
        book.Apply(new Observation(LinkState.Online, []) { Absent = [new("bas-0001", time.GetUtcNow())] }, time.GetUtcNow());
        Assert.Empty(View().Current);
        time.Advance();
        Apply();
        Assert.Empty(View().Current);
    }
}

public sealed partial class AdaptiveMonitoringTests
{
    [Fact]
    public async Task ConcurrentBatteryServicePushTakesPrecedenceOverEntireFallbackBroadcast()
    {
        var clock = new Clock();
        var adapter = new Notifying(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Peer), [adapter], new(), clock);
        await monitor.RefreshAsync();
        clock.Advance();
        adapter.DuringRead = () =>
        {
            adapter.Push!(Observation.Report(clock.Cell(25, "L", source: Origin.Gatt)));
            clock.AdvanceSeconds(1);
            adapter.OverrideRead = new Observation(LinkState.Online,
                [clock.Cell(15, "left", source: Origin.BluetoothAdvert),
                 clock.Cell(10, "right", source: Origin.BluetoothAdvert)], IsSnapshot: true);
        };
        await monitor.RefreshAsync(true);
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(25, card.Percent);
        Assert.Equal(2, card.Active.Current.Count);
        Assert.All(card.Active.Current, sample => Assert.Equal(Origin.Gatt, sample.Value.Source));
    }
}
