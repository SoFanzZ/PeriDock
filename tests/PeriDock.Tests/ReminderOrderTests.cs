using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReminderOrderTests
{
    private sealed class SingleSlot : INotifications
    {
        public Alert? Current { get; set; }
        public bool MayInterrupt => Current is null;
        public bool TryNotify(Alert alert)
        {
            if (!MayInterrupt) return false;
            Current = alert;
            return true;
        }
    }

    [Theory]
    [InlineData(ChargeState.NotCharging, 18, true)]
    [InlineData(ChargeState.Charging, 18, false)]
    [InlineData(ChargeState.Unknown, 18, false)]
    [InlineData(ChargeState.NotCharging, 75, false)]
    public async Task UrgentAlertWinsOverCustomOrderAndEveryDeferredCellIsRechecked(ChargeState nextCharge,
        int nextLevel, bool sendLow)
    {
        var clock = new Clock();
        var first = new Endpoint(new("first", LinkKind.Cable), "测试耳机", DeviceKind.Headset, LinkState.Online);
        var second = new Endpoint(new("second", LinkKind.Receiver), "测试鼠标", DeviceKind.Mouse, LinkState.Online);
        var charge = ChargeState.NotCharging;
        int level = 19;
        var adapter = new TestBrand((endpoint, _) => Task.FromResult(endpoint == first
            ? Observation.Report(clock.Cell(3, "case", ChargeState.Charging), clock.Cell(level, "left", charge))
            : Observation.Report(clock.Cell(8))));
        var prefs = new Preferences { Sort = ListOrder.Custom };
        prefs.Devices[first.Id] = new(Order: 1);
        prefs.Devices[second.Id] = new(Order: 2);
        await using var monitor = new DeviceMonitor(new Inventory(first, second), [adapter], prefs, clock);
        await monitor.RefreshAsync();
        var sink = new SingleSlot();
        Assert.Equal(first.Id, monitor.ReviewReminders(sink).Cards[0].Id);
        Assert.Equal(second.Id, sink.Current?.DeviceId);
        Assert.Equal(AlertSeverity.Critical, sink.Current?.Severity);
        Assert.Single(monitor.Settings.Alerts);

        clock.Advance();
        charge = nextCharge;
        level = nextLevel;
        await monitor.RefreshAsync(true);
        sink.Current = null;
        monitor.ReviewReminders(sink);
        if (sendLow)
        {
            Assert.Equal(first.Id, sink.Current?.DeviceId);
            Assert.Equal("left", sink.Current?.Part);
            Assert.Equal(AlertSeverity.Low, sink.Current?.Severity);
        }
        else Assert.Null(sink.Current);
        sink.Current = null;
        monitor.ReviewReminders(sink);
        Assert.Null(sink.Current);
    }
}
