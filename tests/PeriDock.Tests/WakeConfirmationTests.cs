using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class WakeConfirmationTests
{
    private static readonly Endpoint Mouse = new(new("wake", LinkKind.Receiver), "合成鼠标", DeviceKind.Mouse,
        LinkState.Unknown, PreviewProtocol: true);
    private static readonly Endpoint Keys = new(new("keys", LinkKind.BluetoothLE), "合成键盘", DeviceKind.Keyboard, LinkState.Online);

    private static Observation Hold(Clock clock, int level) =>
        Observation.Report(clock.Cell(level)) with { ConfirmAfterWake = true };

    [Theory]
    [InlineData(0, 30)]
    [InlineData(4, 26)]
    [InlineData(23, 7)]
    [InlineData(24, 36)]
    [InlineData(29, 31)]
    public async Task DeadlineIsPerConnectionRegardlessOfMainPollPhase(int phase, int usualWait)
    {
        var clock = new Clock();
        int reads = 0, otherReads = 0;
        var discovery = new Inventory(Mouse, Keys);
        var adapter = new TestBrand((device, _) =>
        {
            if (device.Id == Mouse.Id)
            {
                reads++;
                return Task.FromResult(Hold(clock, reads == 1 ? 8 : 9));
            }
            otherReads++;
            return Task.FromResult(Observation.Report(clock.Cell(72)));
        });
        await using var monitor = new DeviceMonitor(discovery, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.Null(monitor.NextConfirmationDelay());
        Assert.Equal(0, reads);
        clock.AdvanceSeconds(phase);
        monitor.SetPreview(Mouse.Id, true);
        await monitor.RefreshAsync(true, Mouse.Id);
        Assert.Equal(1, reads);
        Assert.Equal(1, otherReads);
        var pending = monitor.Snapshot().Single(c => c.Id == Mouse.Id);
        Assert.Equal(Failure.Pending, pending.Active.Error);
        Assert.Null(pending.Percent);
        Assert.False(pending.IsLow);
        Assert.False(monitor.Settings.Last.ContainsKey(Mouse.Id));
        var sink = new Notifications();
        monitor.ReviewReminders(sink);
        Assert.Empty(sink.Sent);
        Assert.Equal(TimeSpan.FromSeconds(7), monitor.NextConfirmationDelay());
        int regular = 30 - phase;
        Assert.Equal(usualWait, regular < 7 ? regular + 30 : regular);
        clock.AdjustClock(60);
        clock.AdvanceSeconds(6);
        Assert.False(monitor.HasDueReads());
        Assert.Contains(Mouse.Id, (await monitor.RefreshAsync(true, Mouse.Id)).CoolingDown!);
        await monitor.ConfirmPendingAsync();
        Assert.Equal(1, reads);
        Assert.Equal(TimeSpan.FromSeconds(1), monitor.NextConfirmationDelay());
        clock.AdvanceSeconds(1);
        Assert.True(monitor.HasDueReads());
        Assert.Equal(TimeSpan.Zero, monitor.NextConfirmationDelay());
        int scans = discovery.ScanCount;
        await monitor.ConfirmPendingAsync();
        await monitor.ConfirmPendingAsync();
        Assert.Equal(scans, discovery.ScanCount);
        Assert.Equal(2, reads);
        Assert.Equal(1, otherReads);
        Assert.Null(monitor.NextConfirmationDelay());
        Assert.Equal(9, monitor.Snapshot().Single(c => c.Id == Mouse.Id).Percent);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("lock")]
    [InlineData("release")]
    [InlineData("unplug")]
    [InlineData("revoke")]
    [InlineData("watcher")]
    [InlineData("exit")]
    public async Task InvalidationCancelsThePendingConfirmation(string reason)
    {
        var clock = new Clock();
        var discovery = new Inventory(Mouse);
        int reads = 0;
        var adapter = new TestBrand((_, _) => { reads++; return Task.FromResult(Hold(clock, 45)); });
        await using var monitor = new DeviceMonitor(discovery, [adapter], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(Mouse.Id, true);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.NextConfirmationDelay());
        switch (reason)
        {
            case "pause": monitor.Configure(Mouse.Id, new(Paused: true)); break;
            case "lock": monitor.Suspend(); break;
            case "release": Assert.True(await monitor.ReleaseBusAsync(Mouse.BusId)); break;
            case "unplug": discovery.Remove(new(Mouse.BusId)); break;
            case "revoke": monitor.SetPreview(Mouse.Id, false); break;
            case "watcher": monitor.RevokePreviews(); break;
            case "exit": await monitor.DisposeAsync(); break;
        }
        clock.AdvanceSeconds(9);
        Assert.Null(monitor.NextConfirmationDelay());
        await monitor.ConfirmPendingAsync();
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task SleepingWhileReceiverStayedConnectedDoesNotSpendTheNextWakeBudget()
    {
        var clock = new Clock();
        int reads = 0;
        var adapter = new TestBrand((_, _) => Task.FromResult(++reads switch
        {
            <= 3 => Observation.Fault(Failure.Disconnected, LinkState.Offline),
            4 => Hold(clock, 3),
            5 => Hold(clock, 73),
            _ => Hold(clock, 74)
        }));
        await using var monitor = new DeviceMonitor(new Inventory(Mouse), [adapter], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(Mouse.Id, true);
        for (int i = 0; i < 3; i++)
        {
            await monitor.RefreshAsync(true);
            Assert.Null(monitor.NextConfirmationDelay());
            clock.AdvanceSeconds(180);
        }
        await monitor.RefreshAsync(true);
        for (int i = 0; i < 2; i++)
        {
            Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
            Assert.Equal(TimeSpan.FromSeconds(7), monitor.NextConfirmationDelay());
            clock.AdvanceSeconds(7);
            await monitor.ConfirmPendingAsync();
        }
        Assert.Equal(74, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Equal(6, reads);
        Assert.Null(monitor.NextConfirmationDelay());
    }

    [Fact]
    public async Task ProtectedRouteWaitsForCooldownAndUnstableSamplesReturnToNormalBackoff()
    {
        var clock = new Clock();
        int reads = 0;
        var adapter = new TestBrand((_, _) => Task.FromResult(Hold(clock, ++reads * 20)));
        var device = Mouse with { Key = new("protected", LinkKind.Cable), PreviewProtocol = false, PollSensitive = true };
        await using var monitor = new DeviceMonitor(new Inventory(device), [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.Equal(TimeSpan.FromSeconds(12), monitor.NextConfirmationDelay());
        clock.AdvanceSeconds(7);
        await monitor.ConfirmPendingAsync();
        await monitor.RefreshAsync(true);
        Assert.Equal(1, reads);
        clock.AdvanceSeconds(5);
        await monitor.ConfirmPendingAsync();
        Assert.Equal(2, reads);
        Assert.Equal(TimeSpan.FromSeconds(12), monitor.NextConfirmationDelay());
        clock.AdvanceSeconds(12);
        await monitor.ConfirmPendingAsync();
        Assert.Equal(3, reads);
        Assert.Null(monitor.NextConfirmationDelay());
        clock.AdvanceSeconds(29);
        Assert.False(monitor.HasDueReads());
        clock.AdvanceSeconds(1);
        Assert.True(monitor.HasDueReads());
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task RacesWithRefreshAndRemovalCannotPublishLateSamplesOrReadTwice()
    {
        var clock = new Clock();
        var discovery = new Inventory(Mouse);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        var adapter = new TestBrand(async (_, _) =>
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                entered.SetResult();
                // Model a controller that completes its I/O even after physical removal.
                await release.Task.WaitAsync(TimeSpan.FromSeconds(4), CancellationToken.None);
            }
            return Hold(clock, 80);
        });
        await using var monitor = new DeviceMonitor(discovery, [adapter], new(), clock);
        await monitor.RefreshAsync();
        monitor.SetPreview(Mouse.Id, true);
        await monitor.RefreshAsync();
        clock.AdvanceSeconds(7);
        var confirmation = monitor.ConfirmPendingAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await monitor.ConfirmPendingAsync();
            Assert.Contains(Mouse.Id, (await monitor.RefreshAsync(true)).InProgress!);
            discovery.Remove(new(Mouse.BusId));
        }
        finally { release.TrySetResult(); }
        await confirmation.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(2, reads);
        Assert.Null(monitor.NextConfirmationDelay());
        Assert.DoesNotContain(monitor.Snapshot(), c => c.Percent.HasValue);
    }
}
