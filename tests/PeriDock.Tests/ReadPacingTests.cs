using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReadPacingTests
{
    [Theory]
    [InlineData(0x373b, 0x1012, null, 32)]
    [InlineData(0x320f, 0x5088, "VGN S99 2.4G Dongle", 32)]
    [InlineData(0x3837, 0x1015, "MCHOSE K87 V3 2.4G", 32)]
    [InlineData(0x1532, 0x057a, null, 3)]
    public async Task RepeatedRefreshNeverBurstsAndDoesNotDelayAnotherDevice(int vid, int pid, string? name, int minutes)
    {
        var clock = new Clock();
        var sensitive = HidReplay.At((ushort)vid, (ushort)pid, name);
        var mouse = HidReplay.At(0x373b, 0x1303) with { Key = new("other", LinkKind.Receiver, 1) };
        Assert.True(sensitive.PollSensitive);
        Assert.False(mouse.PollSensitive);
        Assert.Equal(TimeSpan.FromMinutes(minutes), PollPolicy.Next(sensitive, Failure.None, 0, false));
        int reads = 0, others = 0;
        var reader = new TestBrand((current, _) =>
        {
            if (current.Id == sensitive.Id) Interlocked.Increment(ref reads);
            else Interlocked.Increment(ref others);
            return Task.FromResult(Observation.Report(clock.Cell(64)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(sensitive, mouse), [reader], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.Equal(0, reads);
        monitor.SetPreview(sensitive.Id, true);
        await monitor.RefreshAsync(true);
        clock.AdjustClock(30);
        clock.AdvanceSeconds(11);
        for (int i = 0; i < 4; i++)
        {
            var result = await monitor.RefreshAsync(true);
            Assert.True(result.Completed);
            Assert.Equal(sensitive.Id, Assert.Single(result.CoolingDown!));
            Assert.Equal(1, result.SecondsLeft(sensitive.Id));
            Assert.Null(result.SecondsLeft(mouse.Id));
            clock.AdjustClock(-5);
        }
        Assert.Equal(1, reads);
        Assert.Equal(6, others);
        clock.AdvanceSeconds(1);
        Assert.Null((await monitor.RefreshAsync(true)).CoolingDown);
        Assert.Equal(2, reads);
        monitor.SetPreview(sensitive.Id, false);
        Assert.False(monitor.Snapshot().Single(c => c.Device.Id == sensitive.Id).Active.PreviewEnabled);
        var stopped = await monitor.RefreshAsync(true, sensitive.Id);
        Assert.Null(stopped.SecondsLeft(sensitive.Id));
        Assert.Equal(Failure.PreviewDisabled, monitor.Snapshot().Single(c => c.Device.Id == sensitive.Id).Active.Error);
    }

    [Fact]
    public async Task AutomaticReadsLeaveTheKeyboardAloneAcrossItsIdleInterval()
    {
        var device = HidReplay.At(0x320f, 0x5088, "ATK V75X 2.4G Dongle");
        var cable = HidReplay.At(0x320f, 0x5055, "ATK V75X");
        Assert.False(cable.PollSensitive);
        Assert.Equal(TimeSpan.FromMinutes(15), PollPolicy.Next(cable, Failure.None, 0, false));
        var clock = new Clock();
        int reads = 0;
        var adapter = new TestBrand((_, _) =>
        {
            reads++;
            return Task.FromResult(Observation.Report(clock.Cell(62)));
        });
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(device.Id, true);
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        clock.Advance(31);
        Assert.False(monitor.HasDueReads());
        await monitor.RefreshAsync();
        Assert.Equal(1, reads);
        clock.Advance();
        Assert.True(monitor.HasDueReads());
        await monitor.RefreshAsync();
        Assert.Equal(2, reads);
    }
}
