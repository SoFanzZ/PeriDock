using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReceiverSlotTests
{
    private static readonly Endpoint Bolt = HidReplay.At(0x046d, 0xc548);
    private readonly Clock clock = new();

    [Fact]
    public async Task DiscoveryIsSilentAndOneSelectionDoesNotPollEverySlot()
    {
        var reads = new List<int>();
        var adapter = new TestBrand((e, _) =>
        {
            reads.Add(e.Key.Slot!.Value);
            return Task.FromResult(Observation.Fault(Failure.Disconnected, LinkState.Offline));
        });
        var inventory = new Inventory(Bolt);
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync(true);
        Assert.Empty(reads);
        Assert.Single(monitor.Snapshot());
        Assert.Null(monitor.SetReceiverSlot(Bolt.Id, 0, true));
        Assert.Null(monitor.SetReceiverSlot(Bolt.Id, 7, true));
        Assert.Null(monitor.SetReceiverSlot("absent", 2, true));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 4, true));
        Assert.Null(monitor.SetReceiverSlot(Bolt.Id, 4, true));
        await monitor.RefreshAsync(true);
        Assert.Equal(4, Assert.Single(reads));
        Assert.All(monitor.Snapshot(), c => Assert.Equal(8, c.Active.EnabledSlots));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 4, false));
        Assert.Single(monitor.Snapshot());
        await monitor.RefreshAsync(true);
        Assert.Single(reads);
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 4, true));
        inventory.Items = [];
        await monitor.RefreshAsync(true);
        inventory.Items = [Bolt];
        await monitor.RefreshAsync(true);
        Assert.Single(reads);
        Assert.Single(monitor.Snapshot());
    }

    [Fact]
    public async Task SeparateOwnersRemainIndependentAndReplacementRevokesOnlyThatSlot()
    {
        int other = 2;
        var inventory = new Inventory(Bolt);
        var adapter = new TestBrand((e, _) =>
        {
            var slot = e.Key.Slot!.Value;
            var owner = slot == 1 ? 1 : other;
            return Task.FromResult(Observation.Report(clock.Cell(owner * 21)) with
            {
                BindingToken = owner.ToString("X32", System.Globalization.CultureInfo.InvariantCulture),
                ReportedKind = slot == 1 ? DeviceKind.Mouse : DeviceKind.Keyboard
            });
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 1, true));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 2, true));
        await monitor.RefreshAsync(true);
        var cards = monitor.Snapshot();
        Assert.Equal(2, cards.Count);
        var mouse = cards.Single(c => c.Device.Kind == DeviceKind.Mouse);
        var keyboard = cards.Single(c => c.Device.Kind == DeviceKind.Keyboard);
        Assert.Equal(21, mouse.Percent);
        Assert.Equal(42, keyboard.Percent);
        Assert.NotEqual(mouse.Id, keyboard.Id);
        Assert.Equal(3, keyboard.Active.EnabledSlots);
        other = 3;
        clock.Advance();
        await monitor.RefreshAsync(true);
        var changed = monitor.Snapshot().Single(c => c.Device.Key.Slot == 2 && c.Device.Id != keyboard.Device.Id);
        Assert.Null(changed.Percent);
        Assert.False(changed.Active.PreviewEnabled);
        Assert.Equal(1, changed.Active.EnabledSlots);
        Assert.Equal(21, monitor.Snapshot().Single(c => c.Id == mouse.Id).Percent);
        Assert.NotNull(monitor.SetReceiverSlot(mouse.Device.Id, 2, true));
        await monitor.RefreshAsync(true);
        Assert.Equal(63, monitor.Snapshot().Single(c => c.Id == changed.Id).Percent);
        monitor.Suspend();
        Assert.Null(monitor.SetReceiverSlot(mouse.Device.Id, 3, true));
        await monitor.ResumeAsync();
        Assert.All(monitor.Snapshot(), c => Assert.Equal(0, c.Active.EnabledSlots));
    }

    [Fact]
    public async Task SleepingSiblingDoesNotConsumeNextSlotsDeadline()
    {
        var other = new Endpoint(new("other", LinkKind.BluetoothLE), "Other", DeviceKind.Keyboard, LinkState.Online);
        var adapter = new TestBrand(async (device, token) =>
        {
            if (device.Key.Slot == 1) await Task.Delay(Timeout.Infinite, token);
            return device.Key.Slot == 2
                ? Observation.Report(clock.Cell(72)) with { BindingToken = new('B', 32), ReportedKind = DeviceKind.Mouse }
                : Observation.Report(clock.Cell(30));
        });
        await using var monitor = new DeviceMonitor(new Inventory(Bolt, other), [adapter], new(), clock,
            TimeSpan.FromMilliseconds(300));
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 1, true));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 2, true));
        await monitor.RefreshAsync(true).WaitAsync(TimeSpan.FromSeconds(5));
        var cards = monitor.Snapshot();
        Assert.Equal(Failure.Timeout, cards.Single(c => c.Device.Key.Slot == 1).Active.Error);
        Assert.Equal(72, cards.Single(c => c.Device.Key.Slot == 2).Percent);
        Assert.Equal(30, cards.Single(c => c.Device.Id == other.Id).Percent);
    }

    [Fact]
    public async Task KeyboardAndMouseKeepSeparatePollIntervalsOnTheSameReceiver()
    {
        List<int> reads = [];
        var adapter = new TestBrand((device, _) =>
        {
            int slot = device.Key.Slot!.Value;
            reads.Add(slot);
            return Task.FromResult(Observation.Report(clock.Cell(slot * 20)) with
            {
                BindingToken = new((char)('A' + slot), 32),
                ReportedKind = slot == 1 ? DeviceKind.Keyboard : DeviceKind.Mouse
            });
        });
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 1, true));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 2, true));
        await monitor.RefreshAsync();
        clock.Advance(3);
        await monitor.RefreshAsync();
        Assert.Equal([1, 2, 2], reads);
        clock.Advance(12);
        await monitor.RefreshAsync();
        Assert.Equal([1, 2, 2, 1, 2], reads);
    }

    [Fact]
    public async Task RepeatedManualAttemptsBackOffOnlyTheFailingSlotAndReplugRevokesTheTrial()
    {
        List<int> reads = [];
        var inventory = new Inventory(Bolt);
        var adapter = new TestBrand((device, _) =>
        {
            var slot = device.Key.Slot!.Value;
            reads.Add(slot);
            return Task.FromResult(slot == 1 ? Observation.Fault(Failure.Timeout) :
                Observation.Report(clock.Cell(53)) with { BindingToken = new('A', 32), ReportedKind = DeviceKind.Mouse });
        });
        await using var monitor = new DeviceMonitor(inventory, [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 1, true));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 2, true));
        await monitor.RefreshAsync(true);
        await monitor.RefreshAsync(true);
        var result = await monitor.RefreshAsync(true);
        Assert.Equal([1, 2, 1, 2, 2], reads);
        Assert.Equal(Bolt.Id, Assert.Single(result.CoolingDown!));
        Assert.Equal(10, result.SecondsLeft(Bolt.Id));
        clock.AdjustClock(60);
        clock.AdvanceSeconds(9);
        Assert.Equal(1, (await monitor.RefreshAsync(true)).SecondsLeft(Bolt.Id));
        clock.AdvanceSeconds(1);
        await monitor.RefreshAsync(true);
        Assert.Equal(30, (await monitor.RefreshAsync(true)).SecondsLeft(Bolt.Id));
        Assert.Equal(53, monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Percent);
        int count = reads.Count;
        inventory.Remove(new(Bolt.BusId));
        await monitor.RefreshAsync(true);
        Assert.Equal(count, reads.Count);
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 1, true));
        await monitor.RefreshAsync();
        Assert.Equal(count + 1, reads.Count);
        Assert.Equal(1, reads[^1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("00000000000000000000000000000000")]
    [InlineData("FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF")]
    public async Task AStoredChildCannotAuthorizeAnUnidentifiedReadingOnItsSlot(string? unidentified)
    {
        string? token = new string('A', 32);
        var adapter = new TestBrand((d, _) => Task.FromResult(Observation.Report(clock.Cell(
            d.Key.Slot == 1 ? token == unidentified ? 99 : 64 : 24)) with
        {
            BindingToken = d.Key.Slot == 1 ? token : new('B', 32), ReportedKind = DeviceKind.Mouse
        }));
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [adapter], new(), clock);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 1, true));
        Assert.NotNull(monitor.SetReceiverSlot(Bolt.Id, 2, true));
        await monitor.RefreshAsync(true);
        var first = monitor.Snapshot().Single(c => c.Device.Key.Slot == 1);
        Assert.Equal(64, first.Percent);
        monitor.Configure(first.Id, new("办公鼠标"));
        token = unidentified;
        clock.Advance();
        await monitor.RefreshAsync(true);
        var invalid = monitor.Snapshot().Single(c => c.Device.Key.Slot == 1);
        Assert.Equal(first.Id, invalid.Id);
        Assert.Equal("办公鼠标", invalid.Title);
        Assert.Equal(Failure.InvalidReport, invalid.Active.Error);
        Assert.Null(invalid.Percent);
        Assert.Equal(64, Assert.Single(monitor.Settings.Last[first.Id]).Value.Percent);
        var sibling = monitor.Snapshot().Single(c => c.Device.Key.Slot == 2);
        Assert.Equal(24, sibling.Percent);
        Assert.NotEqual(invalid.Title, sibling.Title);
    }

    [Fact]
    public async Task SingleSlotReceiversCannotBeExpanded()
    {
        var d = HidReplay.At(0x046d, 0xc54d);
        await using var monitor = new DeviceMonitor(new Inventory(d), [], new(), clock);
        await monitor.RefreshAsync();
        Assert.Null(monitor.SetReceiverSlot(d.Id, 1, true));
        Assert.Null(monitor.SetReceiverSlot(d.Id, 2, true));
    }
}
