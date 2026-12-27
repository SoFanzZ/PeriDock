using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DriverHandoffTests
{
    private readonly Clock clock = new();
    private static readonly Endpoint Mouse = new(new("bridge", LinkKind.Receiver, 1),
        "测试鼠标", DeviceKind.Mouse, LinkState.Unknown);

    private DeviceMonitor Monitor(Inventory inventory) =>
        new(inventory, [new TestBrand((_, _) => Task.FromResult(Observation.Report(clock.Cell(48))))], new(), clock);

    [Fact]
    public async Task AReusedPathRejectsTheOldCardAndEvenAnOldTargetPairedWithTheFreshCard()
    {
        var inventory = new Inventory(Mouse);
        await using var monitor = Monitor(inventory);
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.Snapshot());
        inventory.Remove(new(Mouse.BusId));
        await monitor.RefreshAsync(true);
        var current = Assert.Single(monitor.Snapshot());
        Assert.Null(await monitor.TryHandoffAsync(first, first.Active));
        Assert.Null(await monitor.TryHandoffAsync(current, first.Active));
        Assert.Equal(48, Assert.Single(monitor.Snapshot()).Percent);
        var lease = await monitor.TryHandoffAsync(current, current.Active);
        Assert.NotNull(lease);
        Assert.True(lease.StillHeld);
        inventory.Remove(new(Mouse.BusId));
        Assert.False(lease.StillHeld);
        lease.Restore();
        await monitor.RefreshAsync(true);
        Assert.Equal(48, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Fact]
    public async Task AFailedBrowserFromAnOlderReleaseCannotReclaimTheNewOne()
    {
        await using var monitor = Monitor(new(Mouse));
        await monitor.RefreshAsync();
        var first = Assert.Single(monitor.Snapshot());
        var firstLease = await monitor.TryHandoffAsync(first, first.Active);
        Assert.NotNull(firstLease);
        Assert.True(firstLease.StillHeld);
        Assert.Null(await monitor.TryHandoffAsync(first, first.Active));
        var released = Assert.Single(monitor.Snapshot());
        Assert.Null(monitor.TryRestoreForDriver(first, null));
        Assert.Null(monitor.TryRestoreForDriver(released, "wrong"));
        Assert.Equal(Mouse.BusId, monitor.TryRestoreForDriver(released, null));
        Assert.False(firstLease.StillHeld);
        await monitor.RefreshAsync(true);
        var next = Assert.Single(monitor.Snapshot());
        var secondLease = await monitor.TryHandoffAsync(next, next.Active);
        Assert.NotNull(secondLease);
        Assert.True(secondLease.StillHeld);
        firstLease.Restore();
        Assert.Null(monitor.TryRestoreForDriver(released, released.Device.Id));
        Assert.True(secondLease.StillHeld);
        var live = Assert.Single(monitor.Snapshot());
        Assert.NotEqual(DriverHandoff.Stamp(released.Active), DriverHandoff.Stamp(live.Active));
        Assert.Equal(Mouse.BusId, monitor.TryRestoreForDriver(live, live.Device.Id));
        Assert.False(secondLease.StillHeld);
        secondLease.Restore();
        await monitor.RefreshAsync(true);
        Assert.Equal(48, Assert.Single(monitor.Snapshot()).Percent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangesDuringDrainSuppressTheBrowserAndResumePolling(bool unplug)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var inventory = new Inventory(Mouse);
        var brand = new TestBrand(async (_, _) =>
        {
            started.TrySetResult();
            await finish.Task;
            return Observation.Report(clock.Cell(63));
        });
        await using var monitor = new DeviceMonitor(inventory, [brand], new(), clock);
        var refresh = monitor.RefreshAsync();
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var card = Assert.Single(monitor.Snapshot());
        var pending = monitor.TryHandoffAsync(card, card.Active);
        try
        {
            Assert.False(pending.IsCompleted);
            if (unplug) inventory.Remove(new(Mouse.BusId));
            else monitor.Configure(card.Id, card.Options with { DriverUrl = "https://example.org/changed" });
        }
        finally { finish.TrySetResult(); }
        Assert.Null(await pending);
        await refresh;
        await monitor.RefreshAsync(true);
        var current = Assert.Single(monitor.Snapshot());
        Assert.False(current.Active.BusReleased);
        Assert.Equal(63, current.Percent);
    }

    [Fact]
    public async Task TwoIndependentInterfacesCanOnlyBeRestoredByTheirOwnCommands()
    {
        var other = Mouse with { Key = new("second", LinkKind.Receiver, 1) };
        await using var monitor = Monitor(new(Mouse, other));
        await monitor.RefreshAsync();
        var cards = monitor.Snapshot();
        var first = cards.Single(c => c.Device.Id == Mouse.Id);
        var second = cards.Single(c => c.Device.Id == other.Id);
        Assert.Null(await monitor.TryHandoffAsync(first, second.Active));
        var a = await monitor.TryHandoffAsync(first, first.Active);
        var b = await monitor.TryHandoffAsync(second, second.Active);
        Assert.NotNull(a);
        Assert.True(a.StillHeld);
        Assert.NotNull(b);
        Assert.True(b.StillHeld);
        a.Restore();
        Assert.True(b.StillHeld);
        Assert.False(a.StillHeld);
        b.Restore();
        Assert.All(monitor.Snapshot(), c => Assert.False(c.Paused));
    }
}
