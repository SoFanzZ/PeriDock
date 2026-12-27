using PeriDock.Application;
using PeriDock.Application.Storage;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReminderTemplateTests
{
    private static readonly Endpoint Radio = new(new("radio", LinkKind.Receiver), "Mouse", DeviceKind.Mouse, LinkState.Online);
    private static readonly Endpoint Wire = Radio with { Key = new("wire", LinkKind.Cable) };
    private readonly Clock clock = new();
    private readonly Notifications sink = new();

    [Fact]
    public async Task DefaultsOnlyAffectNewDevicesIncludingAcrossRestart()
    {
        var saved = new Preferences();
        saved.KnownConnections[Wire.Id] = new(DeviceKind.Mouse, Vendor.Atk, "Wired mouse");
        saved.Devices["custom"] = new("自定", Low: 17, Critical: 4);
        var inventory = new Inventory(Radio);
        await using var m = new DeviceMonitor(inventory, [], saved, clock);
        await m.RefreshAsync();
        Assert.False(m.TrySetReminderTemplate(new(9, 9)));
        Assert.True(m.TrySetReminderTemplate(new(35, 15)));
        var directory = Directory.CreateTempSubdirectory("PeriDock-template-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            store.Save(m.Settings);
            var restored = store.Load().Value;
            Assert.Equal(new ReminderTemplate(35, 15), restored.Reminders);
            Assert.Equal(20, restored.For(Radio.Id).Low);
            Assert.Equal(20, restored.For(Wire.Id).Low);
            Assert.Equal(17, restored.For("custom").Low);
            var next = Wire with { Key = new("new", LinkKind.Cable) };
            await using var after = new DeviceMonitor(new Inventory(next), [], restored, clock);
            await after.RefreshAsync();
            Assert.Equal(new DeviceSettings(Low: 35, Critical: 15), Assert.Single(after.Snapshot()).Options);
            Assert.True(after.TrySetReminderTemplate(new(25, 0)));
            Assert.Equal(35, after.Settings.For(next.Id).Low);
            Assert.Equal(25, after.Settings.For("another").Low);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public async Task FullSettingsTableDoesNotPartlyChangeExistingDevices()
    {
        var p = new Preferences();
        for (int i = 0; i < 500; i++) p.Devices["d" + i] = new();
        await using var m = new DeviceMonitor(new Inventory(Radio), [], p, clock);
        await m.RefreshAsync();
        Assert.False(m.TrySetReminderTemplate(new(45, 30)));
        Assert.Equal(ReminderTemplate.Standard, m.Settings.Reminders);
        Assert.Equal(p.Devices, m.Settings.Devices);
    }

    [Theory]
    [InlineData(25, ChargeState.NotCharging, true)]
    [InlineData(24, ChargeState.NotCharging, false)]
    [InlineData(9, ChargeState.Unknown, false)]
    [InlineData(9, ChargeState.Charging, true)]
    public async Task QuietDischargeSurvivesRebootAndModeSwitchUntilTrustedRecovery(
        int level, ChargeState state, bool recovered)
    {
        var p = new Preferences();
        p.Groups[Radio.Id] = p.Groups[Wire.Id] = Radio.Id;
        await using var m = new DeviceMonitor(new Inventory(Radio),
            [new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(15))))], p, clock);
        await m.RefreshAsync();
        Assert.True(m.TryQuietDischarge(Radio.Id, true));
        Assert.False(m.TryQuietDischarge(Radio.Id, true));
        m.ReviewReminders(sink);
        Assert.Empty(m.Settings.Alerts);
        var directory = Directory.CreateTempSubdirectory("PeriDock-quiet-");
        try
        {
            var store = new JsonSettings(directory.FullName);
            store.Save(m.Settings);
            var loaded = store.Load().Value;
            Assert.NotNull(loaded.For(Radio.Id).QuietDischarge);
            var cell = clock.Cell(5);
            var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(cell)));
            await using var restarted = new DeviceMonitor(new Inventory(Wire), [adapter], loaded, clock);
            async Task Read(Cell value)
            {
                cell = value;
                await restarted.RefreshAsync(true);
                restarted.ReviewReminders(sink);
            }
            clock.Advance();
            await Read(clock.Cell(5));
            Assert.Empty(sink.Sent);
            Assert.NotNull(restarted.Settings.For(Radio.Id).QuietDischarge);
            clock.Advance();
            await Read(clock.Cell(level, charge: state));
            Assert.Equal(recovered, restarted.Settings.For(Radio.Id).QuietDischarge == null);
            if (!recovered) Assert.True(restarted.TryQuietDischarge(Radio.Id, false));
            clock.Advance();
            await Read(clock.Cell(7));
            Assert.Equal(AlertSeverity.Critical, Assert.Single(sink.Sent).Severity);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ANewChargingSignalWithoutPercentEndsQuietAcrossModes(bool fresh)
    {
        var prefs = new Preferences();
        prefs.Groups[Radio.Id] = prefs.Groups[Wire.Id] = Radio.Id;
        var inventory = new Inventory(Radio);
        var start = clock.GetUtcNow();
        var value = clock.Cell(11);
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(value)));
        await using var monitor = new DeviceMonitor(inventory, [adapter], prefs, clock);
        await monitor.RefreshAsync();
        Assert.True(monitor.TryQuietDischarge(Radio.Id, true));
        inventory.Items = [Wire];
        clock.Advance();
        value = clock.Cell(null, charge: ChargeState.Charging) with
        {
            ChargeOnly = true, SampledAt = fresh ? clock.GetUtcNow() : start
        };
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(fresh, monitor.Settings.For(Radio.Id).QuietDischarge == null);
        Assert.Empty(sink.Sent);
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        clock.Advance();
        value = clock.Cell(8);
        await monitor.RefreshAsync(true);
        monitor.ReviewReminders(sink);
        Assert.Equal(fresh ? 1 : 0, sink.Sent.Count);
    }

    [Fact]
    public async Task MissingEarFullCaseOrOldSampleCannotResumeAlerts()
    {
        Cell Ear(int level) => clock.Cell(level, "left") with { Position = BatteryPosition.Left };
        Cell Case() => clock.Cell(100, "case", ChargeState.Full) with { Position = BatteryPosition.Case };
        Cell[] readings = [Ear(12), Case()];
        var adapter = new TestBrand((_, _) => Task.FromResult(Observation.Report(readings) with { IsSnapshot = true }));
        await using var m = new DeviceMonitor(new Inventory(Radio), [adapter], new(), clock);
        await m.RefreshAsync();
        Assert.True(m.TryQuietDischarge(Radio.Id, true));
        var old = Ear(40);
        async Task Check(bool active, params Cell[] cells)
        {
            readings = cells;
            await m.RefreshAsync(true);
            m.ReviewReminders(sink);
            Assert.Equal(active, m.Settings.For(Radio.Id).QuietDischarge != null);
            Assert.Empty(sink.Sent);
        }
        clock.Advance();
        await Check(true, Case());
        clock.Advance();
        await Check(true, Ear(7), Case());
        clock.Advance();
        await Check(true, old with { ReadAt = clock.GetUtcNow() }, Case());
        clock.Advance();
        await Check(false, Ear(35), Case());
    }
}
