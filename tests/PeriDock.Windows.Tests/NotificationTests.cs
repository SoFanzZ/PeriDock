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

    [Theory]
    [InlineData(GattCommunicationStatus.Success)]
    [InlineData(GattCommunicationStatus.AccessDenied)]
    [InlineData(GattCommunicationStatus.ProtocolError)]
    public async Task OptionalStatusIsListenedToAlongsideTheLevelWithoutLosingItOnRefusal(GattCommunicationStatus result)
    {
        var lease = new Lease();
        var modes = new List<Mode>();
        var entries = new[] { (1, GattCharacteristicProperties.Notify), (2, GattCharacteristicProperties.Indicate) };
        var subscribed = await GattBatteryService.ConfigureAsync(lease, entries, (id, mode, _) =>
        {
            modes.Add(mode);
            return Task.FromResult(id == 1 ? GattCommunicationStatus.Success : result);
        }, CancellationToken.None, id => id == 2);
        Assert.Equal([Mode.Notify, Mode.Indicate], modes);
        Assert.Same(lease, subscribed);
        Assert.Equal(0, lease.Closed);
        await lease.DisposeAsync();
        Assert.Equal(1, lease.Closed);
    }

    [Fact]
    public async Task AThrownDenialOfAnOptionalStatusDoesNotCancelAWorkingLevel()
    {
        var lease = new Lease();
        var entries = new[] { (1, GattCharacteristicProperties.Notify), (2, GattCharacteristicProperties.Indicate) };
        var result = await GattBatteryService.ConfigureAsync(lease, entries, (id, _, _) =>
            id == 1 ? Task.FromResult(GattCommunicationStatus.Success) : throw new UnauthorizedAccessException(),
            CancellationToken.None, id => id == 2);
        Assert.Same(lease, result);
        Assert.Equal(0, lease.Closed);
        await lease.DisposeAsync();
        Assert.Equal(1, lease.Closed);
    }

    [Fact]
    public async Task AThrownDenialOfAMandatoryLevelClosesTheSession()
    {
        var lease = new Lease();
        var entries = new[] { (1, GattCharacteristicProperties.Notify), (2, GattCharacteristicProperties.Indicate) };
        var error = await Assert.ThrowsAsync<DeviceException>(() => GattBatteryService.ConfigureAsync(lease, entries,
            (id, _, _) => id == 1 ? Task.FromResult(GattCommunicationStatus.Success) : throw new UnauthorizedAccessException(),
            CancellationToken.None, _ => false).AsTask());
        Assert.Equal(Failure.AccessDenied, error.Reason);
        Assert.Equal(1, lease.Closed);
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
        var target = new GattBatteryComponent(Cell.Main, default, null);
        var age = TimeSpan.FromMinutes(5);
        Assert.Null(target.Notification([39], false, original, corrected, age));
        Assert.Null(target.Notification([39], false, corrected.AddMinutes(-6), corrected, age));
        Assert.Equal(corrected, target.Notification([39], false, corrected, corrected, age)?.Cells.Single().SampledAt);
    }

    [Fact]
    public void DelayedDeliveryCannotRenewAnOldLevelOrCrossSessions()
    {
        var now = DateTimeOffset.UnixEpoch.AddDays(5);
        var age = TimeSpan.FromHours(1);
        var target = new GattBatteryComponent(Cell.Main, default, null);
        Assert.Null(target.Notification([17], false, now.Subtract(age).AddSeconds(-1), now, age));
        Assert.Null(target.Notification([17], false, now.AddSeconds(1), now, age));
        var notified = target.Notification([17], false, now.AddMinutes(-12), now, age)?.Cells.Single();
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
