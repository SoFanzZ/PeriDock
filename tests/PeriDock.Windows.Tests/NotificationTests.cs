using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Windows.Transport;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Mode = Windows.Devices.Bluetooth.GenericAttributeProfile.GattClientCharacteristicConfigurationDescriptorValue;

namespace PeriDock.Windows.Tests;

public sealed class NotificationTests
{
    [Theory]
    [InlineData(GattCharacteristicProperties.Read, Mode.None)]
    [InlineData(GattCharacteristicProperties.Notify, Mode.Notify)]
    [InlineData(GattCharacteristicProperties.Indicate | GattCharacteristicProperties.Read, Mode.Indicate)]
    [InlineData(GattCharacteristicProperties.Indicate | GattCharacteristicProperties.Notify, Mode.Notify)]
    public void OnlyAdvertisedDeliveryModesAreEnabled(GattCharacteristicProperties flags, Mode expected) =>
        Assert.Equal(expected, GattBatteryService.SubscriptionMode(flags));

    [Fact]
    public void DelayedDeliveryCannotRenewAnOldLevelOrCrossSessions()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(5);
        var start = now.AddHours(-1);
        var decoded = BatteryServiceCodec.Parse([17], Cell.Main, now)!;
        Assert.Null(GattBatteryService.Notification(decoded, start.AddSeconds(-1), start));
        Assert.Null(GattBatteryService.Notification(decoded, now.AddSeconds(1), start));
        var notified = GattBatteryService.Notification(decoded, now.AddMinutes(-12), start);
        Assert.NotNull(notified);
        Assert.Equal(now, notified.ReadAt);
        Assert.Equal(now.AddMinutes(-12), notified.SampledAt);
        var samples = new Telemetry();
        samples.Apply(Observation.Report(notified), now);
        var peer = new Endpoint(new("peer", LinkKind.BluetoothLE), "fixture", DeviceKind.Mouse, LinkState.Online);
        var view = samples.View(peer, false, now);
        Assert.True(view.Stale);
        Assert.Null(view.Percent);
    }
}
