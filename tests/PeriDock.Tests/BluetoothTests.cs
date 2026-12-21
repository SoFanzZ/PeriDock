using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BluetoothTests
{
    private readonly Clock time = new();

    private sealed class BatteryService(Clock time) : IBatteryService, IFirmwareReader
    {
        public int Reads, Watches, Details;
        public Task<string?> ReadFirmwareAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Details++;
            if (Failure != Failure.None) throw new DeviceException(Failure);
            return Task.FromResult<string?>("test-only");
        }
        public Failure Failure { get; set; }
        public Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(Failure == Failure.None ? Observation.Report(time.Cell(61, source: Origin.Gatt)) :
                Observation.Fault(Failure, LinkState.Online));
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
    public void FirmwareRevisionRequiresBoundedWellFormedUtf8()
    {
        Assert.Equal("v1.2.7", FirmwareRevision.Decode("v1.2.7\0"u8));
        Assert.Null(FirmwareRevision.Decode([0xff, 0xc3]));
        Assert.Null(FirmwareRevision.Decode("1.0\n5"u8));
        Assert.Null(FirmwareRevision.Decode(new byte[129]));
        Assert.Null(FirmwareRevision.Decode("   "u8));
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
    public async Task UnsupportedBatteryServiceDoesNotRenewOldCache()
    {
        var battery = new BatteryService(time) { Failure = Failure.Unsupported };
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
    public async Task AnUnchangedPropertyMustNotReplaceADirectReadingWithFreshEvidence()
    {
        var battery = new BatteryService(time);
        var device = new Endpoint(new("peer", LinkKind.BluetoothLE), "fixture", DeviceKind.Headset,
            LinkState.Online, SystemPercent: 75);
        var inventory = new Inventory(device);
        Preferences saved;
        await using (var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(time, battery)], new(), time))
        {
            await monitor.RefreshAsync();
            Assert.Equal(75, Assert.Single(monitor.Snapshot()).Percent);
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
