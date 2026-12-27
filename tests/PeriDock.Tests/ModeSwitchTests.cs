using PeriDock.Adapters;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic transports. No hardware commands are issued.
public sealed class ModeSwitchTests
{
    private readonly Clock clock = new();
    private static readonly Endpoint Radio = new(new("rx", LinkKind.Receiver, 1), "radio",
        DeviceKind.Keyboard, LinkState.Unknown);
    private static readonly Endpoint Wired = new(new("cable", LinkKind.Cable), "direct",
        DeviceKind.Keyboard, LinkState.Online);
    private static readonly Endpoint Bluetooth = new(new("bt", LinkKind.BluetoothLE), "keyboard",
        DeviceKind.Keyboard, LinkState.Online, SystemPercent: 15);

    private static Preferences Group(Endpoint wireless)
    {
        var settings = new Preferences();
        settings.Groups[wireless.Id] = settings.Groups[Wired.Id] = wireless.Id;
        settings.Devices[wireless.Id] = new(ShowOnTaskbar: true);
        return settings;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAttachedCableRetiresThePreviousRadioEvidenceExactlyOnce(bool cableFirst)
    {
        var other = Radio with { Key = new("other", LinkKind.Receiver, 1) };
        var reads = 0;
        var unrelated = 0;
        var inventory = new Inventory(Radio, other);
        var adapter = new TestBrand((device, _) => Task.FromResult(device == Wired
            ? Observation.Fault(Failure.Unsupported, LinkState.Online)
            : device == other ? Observation.Report(clock.Cell(62 + ++unrelated))
            : ++reads == 1 ? Observation.Report(clock.Cell(9))
            : Observation.Fault(Failure.Disconnected, LinkState.Offline)));
        await using var monitor = new DeviceMonitor(inventory, [adapter], Group(Radio), clock);
        await monitor.RefreshAsync();
        Assert.Equal(9, Assert.Single(TaskbarDevices.Select(monitor.Snapshot(), false)).Percent);
        inventory.Items = cableFirst ? [Wired, Radio, other] : [Radio, other, Wired];
        await monitor.RefreshAsync();
        var sink = new Notifications();
        var card = Assert.Single(monitor.ReviewReminders(sink).Cards, c => c.Id == Radio.Id);
        Assert.True(card.Online);
        Assert.Equal(LinkKind.Cable, card.Device.Link);
        Assert.Null(card.Percent);
        Assert.Empty(sink.Sent);
        Assert.Empty(TaskbarDevices.Select(monitor.Snapshot(), false));
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
        Assert.Equal(1, unrelated);
    }

    [Theory]
    [InlineData(true, 15, null)]
    [InlineData(false, 15, null)]
    [InlineData(false, 14, 14)]
    public async Task AModeChangeRequiresIndependentEvidenceBeforeShowingAWindowsLevel(
        bool cableFirst, int incoming, int? expected)
    {
        var inventory = new Inventory(Bluetooth);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(clock)], Group(Bluetooth), clock);
        await monitor.RefreshAsync();
        Assert.Equal(15, Assert.Single(monitor.Snapshot()).Percent);
        var arriving = Bluetooth with { SystemPercent = incoming };
        inventory.Items = cableFirst ? [Wired, arriving] : [arriving, Wired];
        clock.Advance();
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(expected, card.Percent);
        Assert.Equal(expected == null ? LinkKind.Cable : LinkKind.BluetoothLE, card.Device.Link);
        Assert.Equal(expected.HasValue, TaskbarDevices.Select([card], false).Any());
    }

    [Fact]
    public async Task MissedCableRemovalDoesNotClassifyTheIncomingLevelAsAnOldCache()
    {
        var inventory = new Inventory(Wired, Bluetooth);
        await using var monitor = new DeviceMonitor(inventory, [new BluetoothAdapter(clock)], Group(Bluetooth), clock);
        await monitor.RefreshAsync();
        Assert.Equal(15, Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance();
        inventory.Items = [Bluetooth with { SystemPercent = 12 }];
        await monitor.RefreshAsync();
        var card = Assert.Single(monitor.Snapshot());
        Assert.Equal(12, card.Percent);
        Assert.Equal(LinkKind.BluetoothLE, card.Device.Link);
    }

    [Fact]
    public async Task CableIsNotAReasonToPollAnAlreadySleepingReceiver()
    {
        var inventory = new Inventory(Radio);
        var reads = 0;
        var adapter = new TestBrand((device, _) =>
        {
            if (device == Radio) reads++;
            return Task.FromResult(Observation.Fault(Failure.Disconnected, LinkState.Offline));
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], Group(Radio), clock);
        await monitor.RefreshAsync();
        inventory.Items = [Wired, Radio];
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        inventory.Remove(new(Wired.BusId));
        inventory.Items = [Radio];
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task ADelayedReceiverResponseCannotReviveAWirelessLevelAfterPluggingIn()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<Observation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var inventory = new Inventory(Radio);
        int reads = 0;
        var adapter = new TestBrand((device, _) =>
        {
            if (device == Wired) return Task.FromResult(Observation.Fault(Failure.Unsupported, LinkState.Online));
            if (Interlocked.Increment(ref reads) > 1)
                return Task.FromResult(Observation.Fault(Failure.Disconnected, LinkState.Offline));
            started.SetResult();
            return finish.Task;
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], Group(Radio), clock);
        var first = monitor.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        inventory.Items = [Radio, Wired];
        var second = monitor.RefreshAsync();
        finish.SetResult(Observation.Report(clock.Cell(4)));
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        Assert.False(monitor.Settings.Last.ContainsKey(Radio.Id));
    }

    [Theory]
    [InlineData("disconnect")]
    [InlineData("pause")]
    [InlineData("disable")]
    public async Task ChargeTargetCannotBridgeASessionChangeBetweenTwoUiFrames(string change)
    {
        int level = 70;
        var inventory = new Inventory(Wired);
        var brand = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(level, charge: ChargeState.Charging))));
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        var sink = new Notifications();
        var options = new DeviceSettings(ChargeTarget: 80);
        monitor.Configure(Wired.Id, options);
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        if (change == "disconnect") inventory.Remove(new(Wired.BusId));
        else
        {
            monitor.Configure(Wired.Id, change == "pause" ? options with { Paused = true } : options with { ChargeTarget = 0 });
            monitor.Configure(Wired.Id, options);
        }
        clock.Advance();
        level = 88;
        await monitor.RefreshAsync(force: true);
        Assert.Equal(88, Assert.Single(monitor.Snapshot()).Percent);
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
    }
}
