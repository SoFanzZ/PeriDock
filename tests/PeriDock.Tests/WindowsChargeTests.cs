using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class WindowsChargeTests
{
    [Theory]
    [InlineData(LinkKind.Usb, true)]
    [InlineData(LinkKind.Cable, false)]
    [InlineData(LinkKind.Bluetooth, true)]
    [InlineData(LinkKind.BluetoothLE, false)]
    public async Task AReportedBitCanChangeWithoutMakingAnOldPercentageFresh(LinkKind link, bool charging)
    {
        var clock = new Clock();
        var endpoint = new Endpoint(new("power", link), "外设", DeviceKind.Mouse, LinkState.Online, SystemPercent: 100)
            { SystemCharging = charging };
        var source = new Inventory(endpoint);
        IDeviceAdapter adapter = endpoint.IsBluetooth ? new BluetoothAdapter(clock) : new UsbPropertyAdapter(clock);
        await using var monitor = new DeviceMonitor(source, [adapter], new(), clock);
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.Snapshot());
        Assert.True(first.Active.Capabilities.HasFlag(Capability.Charging));
        var measurement = Assert.Single(first.Active.Current);
        Assert.Equal(Origin.Windows, measurement.Value.Source);
        Assert.Null(measurement.Value.SampledAt);
        Assert.Equal(PowerSource.Unknown, measurement.Value.Power);
        Assert.Equal(charging ? ChargeState.Charging : ChargeState.NotCharging, measurement.Value.Charge);
        source.Items = [endpoint with { SystemCharging = !charging }];
        clock.Advance();
        await monitor.RefreshAsync();
        var second = Assert.Single(Assert.Single(monitor.Snapshot()).Active.Current);
        Assert.Equal(charging ? ChargeState.NotCharging : ChargeState.Charging, second.Value.Charge);
        Assert.Equal(measurement.EvidenceAt, second.EvidenceAt);
        Assert.Equal(measurement.Value.ReadAt, second.Value.ReadAt);
        source.Items = [endpoint with { SystemCharging = null }];
        clock.Advance(11);
        await monitor.RefreshAsync();
        var expired = Assert.Single(monitor.Snapshot());
        Assert.True(expired.Active.Stale);
        Assert.Null(expired.Percent);
        Assert.Equal(ChargeState.Unknown, Assert.Single(expired.Active.Last).Value.Charge);
        source.Items = [endpoint with { SystemPercent = 99 }];
        clock.Advance();
        await monitor.RefreshAsync();
        var recovered = Assert.Single(monitor.Snapshot());
        Assert.Equal(99, recovered.Percent);
        Assert.Equal(clock.GetUtcNow(), Assert.Single(recovered.Active.Current).EvidenceAt);
    }

    [Fact]
    public async Task NoChargeTargetNotificationFromUnsampledWindowsProperties()
    {
        var clock = new Clock();
        var endpoint = new Endpoint(new("power", LinkKind.Cable), "键盘", DeviceKind.Keyboard, LinkState.Online,
            SystemPercent: 79) { SystemCharging = true };
        var source = new Inventory(endpoint);
        var settings = new Preferences { Devices = { [endpoint.Id] = new(ChargeTarget: 80) } };
        var sink = new Notifications();
        await using var monitor = new DeviceMonitor(source, [new UsbPropertyAdapter(clock)], settings, clock);
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        source.Items = [endpoint with { SystemPercent = 83 }];
        clock.Advance();
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
    }
}
