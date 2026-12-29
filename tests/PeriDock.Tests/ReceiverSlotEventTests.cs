using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReceiverSlotEventTests
{
    private static readonly Endpoint Bolt = HidReplay.At(0x046d, 0xc548);
    private readonly Clock clock = new();

    [Theory]
    [InlineData(0xc548, 0x10, 6)]
    [InlineData(0xc52b, 0x04, 4)]
    [InlineData(0xc532, 0x04, 1)]
    [InlineData(0xc534, 0x03, 2)]
    public void OnlyKnownReceiverAndUnambiguousShortStatusFrames(int product, int protocol, int slot)
    {
        var receiver = HidReplay.At(0x046d, (ushort)product);
        Assert.True(HidPlus.NotificationPort(receiver) is { Page: 0xff00, Usage: 1, InputLength: 7 });
        Assert.Null(HidPlus.NotificationPort(receiver with { PreviewProtocol = false }));
        Assert.Null(HidPlus.NotificationPort(receiver with { ReceiverSlots = 1 }));
        Assert.Null(HidPlus.NotificationPort(receiver with { Interfaces = [receiver.Interfaces![0]] }));
        Assert.Null(HidPlus.NotificationPort(receiver with { UsbMatch = UsbMatch.Ambiguous }));
        byte[] frame = [0x10, (byte)slot, 0x41, (byte)protocol, 0x82, 0x34, 0x12];
        Assert.Equal(new ReceiverSlotLink(slot, true), HidPlus.DecodeLink((ushort)product, frame));
        frame[4] |= 0x40;
        Assert.Equal(new ReceiverSlotLink(slot, false), HidPlus.DecodeLink((ushort)product, frame));
        Assert.Null(HidPlus.DecodeLink(0xc539, frame));
        Assert.Null(HidPlus.DecodeLink((ushort)product, frame.AsSpan(0, 6)));
        for (int i = 0; i < 5; i++)
        {
            var invalid = frame.ToArray();
            invalid[i] = 0;
            Assert.Null(HidPlus.DecodeLink((ushort)product, invalid));
        }
        for (int i = 0; i < 30; i++)
            Assert.False(HidPlus.Request.Get(7, (byte)slot, 0x41, HidPlus.Standard).Matches(frame));
    }

    private sealed class Receiver(Clock time) : IDeviceAdapter, IReceiverSlotEvents
    {
        public string Protocol => "slot-events-test";
        public bool Matches(Endpoint endpoint) => true;
        public Capability Capabilities(Endpoint endpoint) => Capability.Percent;
        public List<int> Reads { get; } = [];
        public List<Action<ReceiverSlotLink>> Observers { get; } = [];
        public int Closed;
        public TaskCompletionSource Retired { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Refuse;
        public bool Offline;
        public Func<Task>? BeforeReply;

        public async Task<Observation> ReadAsync(Endpoint endpoint, CancellationToken token)
        {
            var slot = endpoint.Key.Slot!.Value;
            Reads.Add(slot);
            if (BeforeReply != null) await BeforeReply();
            if (Offline) return Observation.Fault(Failure.Disconnected, LinkState.Offline);
            return Observation.Report(time.Cell(20 * slot)) with
                { BindingToken = new string((char)('A' + slot), 32), ReportedKind = DeviceKind.Mouse };
        }

        public IAsyncDisposable ListenForSlotLinks(Endpoint device, Action<ReceiverSlotLink> notify, CancellationToken token)
        {
            Observers.Add(notify);
            if (Refuse) throw new DeviceException(Failure.Busy);
            return new Lease(this);
        }

        private sealed class Lease(Receiver source) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                source.Closed++;
                source.Retired.TrySetResult();
                return ValueTask.CompletedTask;
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task<string> Select(DeviceMonitor monitor, int slot)
    {
        await monitor.RefreshAsync();
        var anchor = monitor.Snapshot().Single(c => c.Device.Key.Slot == 1).Device.Id;
        Assert.NotNull(monitor.SetReceiverSlot(anchor, slot, true));
        await monitor.RefreshAsync();
        return monitor.Snapshot().Single(c => c.Device.Key.Slot == slot).Device.Id;
    }

    [Fact]
    public async Task ChangingAnotherSlotDoesNotDiscardTheSleepingTile()
    {
        var source = new Receiver(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [source], new(), clock, automaticReadReady: () => true);
        await Select(monitor, 1);
        var second = await Select(monitor, 2);
        var presence = new TaskbarPresence();
        DeviceCard First()
        {
            var card = monitor.Snapshot().Single(c => c.Device.Key.Slot == 1);
            return card with { Options = new(ShowOnTaskbar: true) };
        }
        Assert.Equal(20, Assert.Single(presence.Select([First()], false, true, 0)).Percent);
        source.Observers.Single()(new(1, false));
        Assert.True(Assert.Single(presence.Select([First()], false, true, 1)).WaitingForLink);
        Assert.NotNull(monitor.SetReceiverSlot(second, 2, false));
        Assert.True(Assert.Single(presence.Select([First()], false, true, 2)).WaitingForLink);
        Assert.NotNull(monitor.SetReceiverSlot(First().Device.Id, 1, false));
        Assert.Empty(presence.Select([First()], false, true, 3));
    }

    [Fact]
    public async Task SharedObserverOnlyRecoversSelectedSlotOnceAndExpiresWithTheLastSelection()
    {
        var source = new Receiver(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [source], new(), clock, automaticReadReady: () => true);
        await Select(monitor, 1);
        var second = await Select(monitor, 2);
        Assert.Equal([1, 2], source.Reads);
        var emit = Assert.Single(source.Observers);
        emit(new(3, false));
        emit(new(3, true));
        emit(new(1, true));
        Assert.Null(monitor.NextReceiverCheckDelay());
        emit(new(2, false));
        Assert.Equal(20, monitor.Snapshot().Single(c => c.Device.Key.Slot == 1).Percent);
        Assert.Null(monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Percent);
        Assert.True(monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Active.ReceiverReportsOffline);
        for (int i = 0; i < 100; i++) emit(new(2, true));
        Assert.Equal(TimeSpan.FromMilliseconds(450), monitor.NextReceiverCheckDelay());
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([1, 2], source.Reads);
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([1, 2, 2], source.Reads);
        Assert.Equal(40, monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Percent);
        Assert.False(monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Active.ReceiverReportsOffline);
        emit(new(2, false));
        emit(new(2, true));
        Assert.Equal(TimeSpan.FromSeconds(30), monitor.NextReceiverCheckDelay());
        Assert.NotNull(monitor.SetReceiverSlot(second, 2, false));
        Assert.Equal(0, source.Closed);
        emit(new(2, true));
        Assert.Null(monitor.NextReceiverCheckDelay());
        var first = monitor.Snapshot().Single(c => c.Device.Key.Slot == 1).Device.Id;
        Assert.NotNull(monitor.SetReceiverSlot(first, 1, false));
        await source.Retired.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, source.Closed);
        emit(new(1, true));
        clock.Advance();
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([1, 2, 2], source.Reads);
    }

    [Fact]
    public async Task LinkDownWhileAnotherChildIsReadingCancelsTheQueuedSlotBeforeIo()
    {
        var source = new Receiver(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [source], new(), clock, automaticReadReady: () => true);
        await Select(monitor, 1);
        await Select(monitor, 2);
        var emit = Assert.Single(source.Observers);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BeforeReply = () => { started.TrySetResult(); return finish.Task; };
        var batch = monitor.RefreshAsync(true);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        emit(new(2, false));
        finish.SetResult();
        await batch;
        Assert.Equal([1, 2, 1], source.Reads);
        Assert.Equal(20, monitor.Snapshot().Single(c => c.Device.Key.Slot == 1).Percent);
        Assert.Null(monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Percent);
        emit(new(2, true));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([1, 2, 1, 2], source.Reads);
        Assert.Equal(40, monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Percent);
    }

    [Fact]
    public async Task LosingLinkDuringPollDiscardsLateReportAndFailedWakeCannotLoop()
    {
        var source = new Receiver(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [source], new(), clock, automaticReadReady: () => true);
        await Select(monitor, 1);
        var emit = Assert.Single(source.Observers);
        var reply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.BeforeReply = () => { arrived.TrySetResult(); return reply.Task; };
        var poll = monitor.RefreshAsync(true);
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(poll.IsCompleted);
        emit(new(1, false));
        reply.SetResult();
        await poll;
        Assert.Null(Assert.Single(monitor.Snapshot()).Percent);
        source.Offline = true;
        emit(new(1, true));
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(true);
        Assert.Equal([1, 1, 1], source.Reads);
        clock.Advance();
        emit(new(1, true));
        Assert.Null(monitor.NextReceiverCheckDelay());
        monitor.Suspend();
        await source.Retired.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, source.Closed);
    }

    [Fact]
    public async Task LostPermissionBeforeDeadlineAndRetiredFeedNeverCauseReads()
    {
        var source = new Receiver(clock) { Offline = true };
        bool ready = true;
        var inventory = new Inventory(Bolt);
        await using var monitor = new DeviceMonitor(inventory, [source], new(), clock, automaticReadReady: () => ready);
        await Select(monitor, 2);
        var emit = Assert.Single(source.Observers);
        emit(new(2, true));
        ready = false;
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        ready = true;
        inventory.Remove(new(Bolt.BusId));
        await source.Retired.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(1, source.Closed);
        emit(new(2, true));
        Assert.Null(monitor.NextReceiverCheckDelay());
        Assert.Equal([2], source.Reads);
    }

    [Fact]
    public async Task VendorHandoffClosesTheSharedReaderAndAnOldCallbackCannotTargetANewSession()
    {
        var source = new Receiver(clock);
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [source], new(), clock, automaticReadReady: () => true);
        await Select(monitor, 1);
        await Select(monitor, 2);
        var previous = Assert.Single(source.Observers);
        previous(new(1, false));
        previous(new(1, true));
        Assert.True(await monitor.ReleaseBusAsync(Bolt.BusId));
        Assert.Equal(1, source.Closed);
        Assert.Null(monitor.NextReceiverCheckDelay());
        monitor.RestoreBus(Bolt.BusId);
        await monitor.RefreshAsync(true);
        Assert.Equal(2, source.Observers.Count);
        previous(new(2, false));
        Assert.Equal(40, monitor.Snapshot().Single(c => c.Device.Key.Slot == 2).Percent);
        var current = source.Observers.Last();
        for (int i = 1; i <= 2; i++)
        {
            current(new(i, false));
            current(new(i, true));
        }
        clock.AdvanceSeconds(1);
        await monitor.CheckReceiverLinksAsync(false);
        Assert.Equal([1, 2, 1, 2, 1, 2], source.Reads);
        Assert.Null(monitor.NextReceiverCheckDelay());
    }

    [Fact]
    public async Task DeniedObserverPreservesBatteryAndDoesNotRetryEveryRefresh()
    {
        var source = new Receiver(clock) { Refuse = true };
        await using var monitor = new DeviceMonitor(new Inventory(Bolt), [source], new(), clock, automaticReadReady: () => true);
        await Select(monitor, 1);
        await monitor.RefreshAsync(true);
        Assert.Equal(20, Assert.Single(monitor.Snapshot()).Percent);
        Assert.Single(source.Observers);
        Assert.Equal([1, 1], source.Reads);
    }
}
