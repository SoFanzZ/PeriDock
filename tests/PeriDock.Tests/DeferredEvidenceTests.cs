using PeriDock.Application;
using PeriDock.Application.BatteryEngine;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DeferredEvidenceTests
{
    private static DeviceCard Card(DeviceKind kind, RecordedCell sample)
    {
        var endpoint = new Endpoint(new("offline-demo", LinkKind.BluetoothLE), "fixture", kind, LinkState.Online);
        var view = new ChannelView(endpoint, LinkState.Online, Failure.None, [sample], [sample], false);
        return new(endpoint.Id, endpoint.Name, new() { ChargeTarget = 80, ShowOnTaskbar = true }, view, [view], false);
    }

    [Theory]
    [InlineData(DeviceKind.Keyboard, Origin.Gatt, 35)]
    [InlineData(DeviceKind.Headset, Origin.BluetoothAdvert, 4)]
    [InlineData(DeviceKind.Mouse, Origin.VendorHid, 10)]
    [InlineData(DeviceKind.Headset, Origin.Gatt, 10)]
    [InlineData(DeviceKind.Gamepad, Origin.Windows, 10)]
    public void AQueuedFrameMustStillBeCurrentAtThePointOfUse(DeviceKind kind, Origin source, int minutes)
    {
        var clock = new Clock();
        var now = clock.GetUtcNow();
        var reading = new RecordedCell(clock.Cell(10, source: source), now);
        var card = Card(kind, reading);
        var limit = now.AddMinutes(minutes);
        var stale = limit.AddTicks(1);
        var sink = new Notifications();
        var prefs = new Preferences();
        Assert.False(Alerts.Review(card, prefs, sink, stale));
        Assert.Empty(sink.Sent);
        Assert.Empty(prefs.Alerts);
        Assert.Null(ReadingPolicy.ForHistory(card.Active, reading, stale));
        Assert.False(card.Active.IsMeasuredAt(reading, stale));
        Assert.Equal(source != Origin.Windows, card.Active.IsMeasuredAt(reading, limit));
        Assert.False(card.Active.IsMeasuredAt(reading with { Value = reading.Value with { Part = "other" } }, now));
        var history = new BatteryHistory(null, now, clock: clock);
        Assert.False(history.Observe([card], stale));
        Assert.Empty(history.Snapshot().Series);
        Assert.True(Alerts.Review(card, prefs, sink, limit));
        Assert.Equal(10, Assert.Single(sink.Sent).Percent);
        if (source != Origin.Windows) Assert.NotNull(ReadingPolicy.ForHistory(card.Active, reading, limit));
    }

    [Fact]
    public void ADelayedRecoveryDoesNotRearmAnAlertLatch()
    {
        var clock = new Clock();
        var low = Card(DeviceKind.Mouse, new(clock.Cell(5), clock.GetUtcNow()));
        var sink = new Notifications();
        var settings = new Preferences();
        Assert.True(Alerts.Review(low, settings, sink, clock.GetUtcNow()));
        clock.Advance();
        var recovered = Card(DeviceKind.Mouse, new(clock.Cell(80), clock.GetUtcNow()));
        clock.Advance(11);
        Assert.False(Alerts.Review(recovered, settings, sink, clock.GetUtcNow()));
        Assert.Single(settings.Alerts);
        Assert.Single(sink.Sent);
    }

    [Fact]
    public void DischargeQuietCanOnlyBeginAndRecoverFromCurrentEvidence()
    {
        var clock = new Clock();
        var card = Card(DeviceKind.Headset, new(clock.Cell(10), clock.GetUtcNow()));
        var quiet = Assert.IsType<DischargeQuiet>(DischargeQuiet.Begin(card, clock.GetUtcNow()));
        clock.Advance();
        var recovered = Card(DeviceKind.Headset, new(clock.Cell(80), clock.GetUtcNow()));
        Assert.Null(quiet.Review(recovered, clock.GetUtcNow()));
        clock.Advance(11);
        Assert.Null(DischargeQuiet.Begin(card, clock.GetUtcNow()));
        Assert.Same(quiet, quiet.Review(recovered, clock.GetUtcNow()));
    }

    [Fact]
    public void ADelayedThresholdCrossingCannotSendAnOldChargeReminder()
    {
        var clock = new Clock();
        var reminders = new ChargeReminders();
        var sink = new Notifications();
        DeviceCard Charging(int value) => Card(DeviceKind.Mouse,
            new(clock.Cell(value, charge: ChargeState.Charging), clock.GetUtcNow()));
        reminders.Review([Charging(65)], clock.GetUtcNow(), sink);
        clock.Advance();
        var target = Charging(81);
        clock.Advance(11);
        reminders.Review([target], clock.GetUtcNow(), sink);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public void AStatusFromTheFutureOrEvidenceAfterReceptionCannotValidateAGauge()
    {
        var clock = new Clock();
        var now = clock.GetUtcNow();
        var sample = new RecordedCell(clock.Cell(6, source: Origin.Gatt), now);
        foreach (var invalid in new[]
        {
            sample with { EvidenceAt = now.AddSeconds(1) },
            sample with { PowerObservedAt = now.AddMinutes(4) },
            sample with { PowerObservedAt = now.AddTicks(-1) }
        })
        {
            var card = Card(DeviceKind.Headset, invalid);
            var later = now.AddSeconds(2);
            Assert.False(Alerts.Review(card, new(), new Notifications(), later));
            Assert.Null(ReadingPolicy.ForHistory(card.Active, invalid, later));
        }
    }
}
