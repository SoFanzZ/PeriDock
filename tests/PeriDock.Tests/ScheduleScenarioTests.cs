using System.Collections.Concurrent;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

// A deterministic logical clock exercises scheduling only. These are not hardware or performance measurements.
public sealed class ScheduleScenarioTests
{
    [Fact]
    public async Task OpeningThePanelCanRecheckASleepingReceiverOnceWithoutPollingOtherChannels()
    {
        var clock = new Clock();
        var sleeping = new Endpoint(new("radio", LinkKind.Receiver), "fixture", DeviceKind.Mouse, LinkState.Unknown);
        var keyboard = new Endpoint(new("ble", LinkKind.BluetoothLE), "fixture", DeviceKind.Keyboard, LinkState.Online);
        var calls = new ConcurrentDictionary<string, int>();
        var adapter = new TestBrand((device, _) =>
        {
            var total = calls.AddOrUpdate(device.Id, 1, (_, count) => count + 1);
            return Task.FromResult(device.Id == sleeping.Id && total == 1
                ? Observation.Fault(Failure.Disconnected, LinkState.Offline)
                : Observation.Report(clock.Cell(56)));
        });
        var inventory = new Inventory(sleeping, keyboard);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.False(monitor.RequestVisibleLinkChecks());
        clock.Advance();
        monitor.Configure(sleeping.Id, new(Hidden: true));
        Assert.False(monitor.RequestVisibleLinkChecks());
        monitor.Configure(sleeping.Id, new());
        Assert.True(monitor.RequestVisibleLinkChecks());
        Assert.False(monitor.RequestVisibleLinkChecks());
        await monitor.RefreshAsync();
        Assert.Equal(2, calls[sleeping.Id]);
        Assert.Equal(1, calls[keyboard.Id]);
        Assert.Equal(56, monitor.Snapshot().Single(c => c.Device.Id == sleeping.Id).Percent);
        clock.Advance();
        Assert.False(monitor.RequestVisibleLinkChecks());
        inventory.Items = [keyboard];
        await monitor.RefreshAsync();
        Assert.False(monitor.RequestVisibleLinkChecks());
    }

    [Fact]
    public async Task OpeningThePanelRespectsErrorsManualPauseAndExperimentalOptIn()
    {
        var clock = new Clock();
        var receiver = new Endpoint(new("radio", LinkKind.Receiver), "fixture", DeviceKind.Mouse, LinkState.Unknown);
        var experimental = receiver with { Key = new("preview", LinkKind.Receiver), PreviewProtocol = true };
        var brand = new TestBrand((device, _) => Task.FromResult(device.PreviewProtocol
            ? Observation.Fault(Failure.Disconnected, LinkState.Offline) : Observation.Fault(Failure.AccessDenied)));
        await using var monitor = new DeviceMonitor(new Inventory(receiver, experimental), [brand], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(experimental.Id, true);
        await monitor.RefreshAsync(true);
        clock.Advance();
        Assert.False(monitor.RequestVisibleLinkChecks());
        monitor.Suspend();
        Assert.False(monitor.RequestVisibleLinkChecks());
    }

    [Fact]
    public async Task EightSimulatedHoursWithFiveChannelsPreserveHealthyCadencesAndBoundRetries()
    {
        var clock = new Clock();
        var first = new Endpoint(new("shared", LinkKind.Receiver, 1), "same-name", DeviceKind.Mouse, LinkState.Unknown);
        var second = first with { Key = new("shared", LinkKind.Receiver, 2) };
        var keyboard = new Endpoint(new("keys", LinkKind.BluetoothLE), "test-keyboard", DeviceKind.Keyboard, LinkState.Online);
        var headset = new Endpoint(new("audio", LinkKind.Bluetooth), "test-headset", DeviceKind.Headset,
            LinkState.Online, SystemPercent: 37);
        var blocked = first with { Key = new("independent", LinkKind.Receiver, 1) };
        var inventory = new Inventory(first, second, keyboard, headset, blocked);
        var calls = new ConcurrentDictionary<string, int>();
        var attemptsDuringOutage = new List<int>();
        var reminders = new Notifications();
        var archive = new BatteryHistory(null, clock.GetUtcNow());
        int minute = 0, sharedRequests = 0, collisions = 0;
        var adapter = new TestBrand(async (device, ct) =>
        {
            bool shared = device.BusId == first.BusId;
            if (shared && Interlocked.Increment(ref sharedRequests) != 1) Interlocked.Increment(ref collisions);
            try
            {
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                calls.AddOrUpdate(device.Id, 1, (_, total) => total + 1);
                if (device.Id == second.Id && minute is >= 60 and < 120)
                {
                    attemptsDuringOutage.Add(minute);
                    return Observation.Fault(Failure.Disconnected, LinkState.Offline);
                }
                if (device.Id == blocked.Id && minute < 180) throw new DeviceException(Failure.Busy);
                if (device.Id == headset.Id)
                    return Observation.Report(clock.Cell(device.SystemPercent, source: Origin.Windows, charge: ChargeState.Unknown));
                return Observation.Report(clock.Cell(device.Id == first.Id && minute >= 300 ? 18 : 64,
                    source: device.IsBluetooth ? Origin.Gatt : Origin.VendorHid));
            }
            finally { if (shared) Interlocked.Decrement(ref sharedRequests); }
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        for (; minute <= 480; minute++)
        {
            if (minute == 240) inventory.Items = [first, second, keyboard, headset with { SystemPercent = 35 }, blocked];
            await monitor.RefreshAsync();
            var cards = monitor.Snapshot();
            DeviceCard Find(Endpoint endpoint) => cards.Single(c => c.Device.Id == endpoint.Id);
            Assert.Equal(5, cards.Count);
            Assert.Equal(minute < 300 ? 64 : 18, Find(first).Percent);
            Assert.Equal(64, Find(keyboard).Percent);
            if (minute is >= 60 and < 120)
            {
                Assert.Null(Find(second).Percent);
                Assert.Equal(64, Assert.Single(Find(second).Active.Last).Value.Percent);
            }
            if (minute == 240) Assert.Equal(35, Find(headset).Percent);
            if (minute is 60 or 260) Assert.True(Find(headset).Active.Stale);
            if (minute < 180) Assert.Equal(Failure.Busy, Find(blocked).Active.Error);
            if (minute > 225) Assert.Equal(64, Find(blocked).Percent);
            monitor.ReviewReminders(reminders);
            archive.Observe(cards, clock.GetUtcNow());
            clock.Advance();
        }
        Assert.Equal(161, calls[first.Id]);
        Assert.Equal(33, calls[keyboard.Id]);
        Assert.Equal([60, 63, 69, 81, 96, 111], attemptsDuringOutage);
        Assert.InRange(calls[blocked.Id], 90, 125);
        Assert.Equal(0, collisions);
        Assert.Equal(first.Id, Assert.Single(reminders.Sent).DeviceId);
        Assert.Equal(4, archive.Snapshot().Series.Count);
        Assert.Empty(archive.For(headset.Id, Cell.Main, DateTimeOffset.MinValue));
        Assert.Contains(archive.For(second.Id, Cell.Main, DateTimeOffset.MinValue), p => p.BreakBefore);
    }
}
