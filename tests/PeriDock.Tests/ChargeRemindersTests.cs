using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ChargeRemindersTests
{
    private readonly Clock clock = new();
    private readonly Notifications sink = new();
    private static readonly Endpoint Endpoint = new(new("fixture", LinkKind.BluetoothLE), "A", DeviceKind.Headset, LinkState.Online);

    [Theory]
    [InlineData(80)]
    [InlineData(90)]
    public async Task RequiresCrossingAndRearmsOnlyOnANewCharge(int target)
    {
        var level = target;
        var state = ChargeState.Charging;
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(level, charge: state))));
        await using var monitor = new DeviceMonitor(new Inventory(Endpoint), [adapter], new(), clock);
        monitor.Configure(Endpoint.Id, new(ChargeTarget: target));
        async Task Read(int value, ChargeState charge)
        {
            level = value;
            state = charge;
            clock.Advance();
            await monitor.RefreshAsync(true);
            monitor.ReviewReminders(sink);
        }
        await Read(target, ChargeState.Charging);
        Assert.True(Assert.Single(monitor.Snapshot()).Active.ChargeStartedAtTarget);
        await Read(target - 1, ChargeState.Charging);
        await Read(target, ChargeState.Charging);
        Assert.Empty(sink.Sent);
        for (int i = 0; i < 2; i++)
        {
            await Read(60, ChargeState.Discharging);
            await Read(target - 2, ChargeState.Charging);
            await Read(target + 1, ChargeState.Charging);
            Assert.False(Assert.Single(monitor.Snapshot()).Active.ChargeStartedAtTarget);
            await Read(target - 1, ChargeState.Charging);
            await Read(target + 1, ChargeState.Charging);
            await Read(100, ChargeState.Full);
            Assert.Equal(i + 1, sink.Sent.Count);
        }
        Assert.All(sink.Sent, alert => Assert.Equal(AlertSeverity.Target, alert.Severity));
    }

    [Fact]
    public async Task OneHundredWithoutConfirmedFullNeverTriggersFullAndQuietPeriodsRecheckCurrentParts()
    {
        Observation Sample(ChargeState state) => Observation.Report(clock.Cell(100, "left", state), clock.Cell(85, "right", ChargeState.Charging));
        var sample = Sample(ChargeState.Charging);
        var adapter = new TestBrand((_, _) => Task.FromResult(sample));
        await using var monitor = new DeviceMonitor(new Inventory(Endpoint), [adapter], new(), clock);
        monitor.Configure(Endpoint.Id, new(ChargeTarget: 100));
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        clock.Advance();
        sample = Sample(ChargeState.Full);
        sink.MayInterrupt = false;
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        sink.MayInterrupt = true;
        sink.Available = false;
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        sink.Available = true;
        monitor.ReviewReminders(sink);
        monitor.ReviewReminders(sink);
        var full = Assert.Single(sink.Sent);
        Assert.Equal("left", full.Part);
        Assert.Equal(AlertSeverity.Full, full.Severity);
    }

    [Theory]
    [InlineData(ChargeState.Unknown, false, 90)]
    [InlineData(ChargeState.Discharging, false, 90)]
    [InlineData(ChargeState.Charging, true, 90)]
    [InlineData(ChargeState.Charging, false, 0)]
    public async Task UnknownDischargingMutedAndDisabledDoNotNotify(ChargeState charge, bool muted, int target)
    {
        int level = 70;
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(level, charge: charge))));
        await using var monitor = new DeviceMonitor(new Inventory(Endpoint), [adapter], new(), clock);
        monitor.Configure(Endpoint.Id, new(ChargeTarget: target, Muted: muted));
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        level = 95;
        clock.Advance();
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
    }

    [Fact]
    public async Task SuppressedAlertCannotOutliveTheSession()
    {
        int level = 64;
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(level, charge: ChargeState.Charging))));
        var inventory = new Inventory(Endpoint);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        monitor.Configure(Endpoint.Id, new(ChargeTarget: 80));
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        clock.Advance();
        level = 88;
        sink.MayInterrupt = false;
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        inventory.Items = [];
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        inventory.Items = [Endpoint];
        sink.MayInterrupt = true;
        await monitor.RefreshAsync();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
    }
}
