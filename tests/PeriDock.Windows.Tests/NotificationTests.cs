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
    public void StatusIndicationsAreOnlyUsedWhenLevelNotificationsAreUnavailable()
    {
        Assert.True(GattBatteryService.UseStatusNotifications(GattCharacteristicProperties.Read,
            GattCharacteristicProperties.Indicate));
        Assert.False(GattBatteryService.UseStatusNotifications(GattCharacteristicProperties.Notify,
            GattCharacteristicProperties.Indicate));
        Assert.False(GattBatteryService.UseStatusNotifications(GattCharacteristicProperties.Read,
            GattCharacteristicProperties.Read));
    }

    private sealed class Lease : IAsyncDisposable
    {
        public int Closed { get; private set; }
        public ValueTask DisposeAsync()
        {
            Closed++;
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(GattCommunicationStatus.AccessDenied, Failure.AccessDenied)]
    [InlineData(GattCommunicationStatus.Unreachable, Failure.Disconnected)]
    [InlineData(GattCommunicationStatus.ProtocolError, Failure.InvalidReport)]
    [InlineData((GattCommunicationStatus)99, Failure.Unavailable)]
    public async Task PartialConfigurationIsRolledBack(GattCommunicationStatus status, Failure expected)
    {
        var lease = new Lease();
        var entries = new[] { (1, GattCharacteristicProperties.Notify), (2, GattCharacteristicProperties.Indicate) };
        var writes = new List<Mode>();
        var error = await Assert.ThrowsAsync<DeviceException>(() => GattBatteryService.ConfigureAsync(
            lease, entries, (key, mode, _) =>
            {
                writes.Add(mode);
                return Task.FromResult(key == 1 ? GattCommunicationStatus.Success : status);
            }, CancellationToken.None).AsTask());
        Assert.Equal(expected, error.Reason);
        Assert.Equal([Mode.Notify, Mode.Indicate], writes);
        Assert.Equal(1, lease.Closed);
    }

    [Fact]
    public async Task NoModeClosesLocallyAndSuccessTransfersOwnership()
    {
        var lease = new Lease();
        Assert.Null(await GattBatteryService.ConfigureAsync(lease, new[] { (1, GattCharacteristicProperties.Read) },
            (_, _, _) => throw new InvalidOperationException(), CancellationToken.None));
        Assert.Equal(1, lease.Closed);

        var active = new Lease();
        var result = await GattBatteryService.ConfigureAsync(active, new[] { (1, GattCharacteristicProperties.Notify) },
            (_, _, _) => Task.FromResult(GattCommunicationStatus.Success), CancellationToken.None);
        Assert.NotNull(result);
        Assert.Same(active, result);
        Assert.Equal(0, active.Closed);
        await result.DisposeAsync();
        Assert.Equal(1, active.Closed);
    }

    [Fact]
    public async Task CancellationBetweenWritesAbortsRemainingParts()
    {
        var lease = new Lease();
        using var stop = new CancellationTokenSource();
        var entries = new[] { (1, GattCharacteristicProperties.Notify), (2, GattCharacteristicProperties.Indicate) };
        int writes = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GattBatteryService.ConfigureAsync(
            lease, entries, (_, _, _) =>
            {
                writes++;
                stop.Cancel();
                return Task.FromResult(GattCommunicationStatus.Success);
            }, stop.Token).AsTask());
        Assert.Equal(1, writes);
        Assert.Equal(1, lease.Closed);
    }

    [Fact]
    public void AClockCorrectionAllowsNewNotificationsButRejectsFutureDelivery()
    {
        var original = DateTimeOffset.UnixEpoch.AddDays(2);
        var corrected = original.AddHours(-2);
        var decoded = BatteryServiceCodec.Parse([39], Cell.Main, corrected)!;
        var age = TimeSpan.FromMinutes(5);
        Assert.Null(GattBatteryService.Notification(decoded, original, age));
        Assert.Null(GattBatteryService.Notification(decoded, corrected.AddMinutes(-6), age));
        Assert.Equal(corrected, GattBatteryService.Notification(decoded, corrected, age)?.SampledAt);
    }

    [Fact]
    public void DelayedDeliveryCannotRenewAnOldLevelOrCrossSessions()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(5);
        var age = TimeSpan.FromHours(1);
        var decoded = BatteryServiceCodec.Parse([17], Cell.Main, now)!;
        Assert.Null(GattBatteryService.Notification(decoded, now.Subtract(age).AddSeconds(-1), age));
        Assert.Null(GattBatteryService.Notification(decoded, now.AddSeconds(1), age));
        var notified = GattBatteryService.Notification(decoded, now.AddMinutes(-12), age);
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
