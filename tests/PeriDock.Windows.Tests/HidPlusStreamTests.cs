using System.IO;
using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class HidPlusStreamTests
{
    private sealed class Port(params byte[][] reports) : MemoryStream
    {
        private int index;
        public int Writes;
        public int Outstanding;
        public override async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken token = default)
        {
            Outstanding++;
            try
            {
                if (index >= reports.Length) await Task.Delay(Timeout.Infinite, token);
                var data = reports[index++];
                data.CopyTo(destination);
                return data.Length;
            }
            finally { Outstanding--; }
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            Writes++;
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(7, 20)]
    [InlineData(20, 7)]
    public async Task CrossCollectionReplySkipsForeignTrafficAndDrainsTheOtherRead(int send, int receive)
    {
        var request = HidPlus.Request.Ping(send, 3);
        var frame = new byte[receive];
        request.Data.Span[..7].CopyTo(frame);
        frame[0] = (byte)(receive == 7 ? 0x10 : 0x11);
        frame[4] = 4;
        var other = frame.ToArray();
        other[1] = 2;
        var notification = frame.ToArray();
        notification[3] = 0x10;
        using var primary = new Port();
        using var companion = new Port(other, notification, frame);
        await using var io = new HidPlusStreams(primary, send, companion, receive, () => true, 3, 0xc548);
        Assert.Equal(frame, (await io.ExchangeAsync(request, default)).ToArray());
        Assert.Equal(1, primary.Writes);
        Assert.Equal(0, companion.Writes);
        Assert.Equal(0, primary.Outstanding + companion.Outstanding);
        await io.DisposeAsync();
        Assert.False(primary.CanRead || companion.CanRead);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => io.ExchangeAsync(request, default));
    }

    [Fact]
    public async Task TransportRejectsRequestsForOtherAddressesBeforeAnyWrite()
    {
        using var primary = new Port();
        using var companion = new Port();
        await using var io = new HidPlusStreams(primary, 20, companion, 7, () => true, 3, 0xc548);
        foreach (byte address in new byte[] { 1, 2, 4, 5, 6, 0xff })
        {
            var error = await Assert.ThrowsAsync<DeviceException>(
                () => io.ExchangeAsync(HidPlus.Request.Ping(20, address), default));
            Assert.Equal(Failure.Unsupported, error.Reason);
        }
        Assert.Equal(0, primary.Writes + companion.Writes);
    }

    [Theory]
    [InlineData(7, 20, 0xc52b, 0x04)]
    [InlineData(20, 7, 0xc548, 0x10)]
    public async Task DisconnectOnSelectedSlotBeatsAnAlreadyQueuedBatteryReply(int send, int receive,
        int product, int linkProtocol)
    {
        var request = HidPlus.Request.Get(send, 3, 5, HidPlus.Unified);
        var reply = request.Data.ToArray();
        reply[4] = 74;
        byte[] loss = [0x10, 3, 0x41, (byte)linkProtocol, 0x42, 2, 3];
        using var primary = send == 7 ? new Port(loss, reply) : new Port(reply);
        using var companion = receive == 7 ? new Port(loss) : new Port();
        await using var io = new HidPlusStreams(primary, send, companion, receive, () => true, 3, (ushort)product);
        var error = await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(request, default));
        Assert.Equal(Failure.Disconnected, error.Reason);
        Assert.Equal(1, primary.Writes);
        Assert.Equal(0, primary.Outstanding + companion.Outstanding);
    }

    [Fact]
    public async Task AnotherSlotDisconnectDoesNotInterruptTheSelectedSlot()
    {
        var request = HidPlus.Request.Get(7, 3, 5, HidPlus.Unified);
        var reply = request.Data.ToArray();
        reply[4] = 74;
        using var primary = new Port([0x10, 2, 0x41, 0x04, 0x42, 2, 3], reply);
        using var companion = new Port();
        await using var io = new HidPlusStreams(primary, 7, companion, 20, () => true, 3, 0xc52b);
        Assert.Equal(reply, (await io.ExchangeAsync(request, default)).ToArray());
        Assert.Equal(0, primary.Outstanding + companion.Outstanding);
    }

    [Fact]
    public async Task PassiveSlotHandleDrainsWithoutWritesAndIgnoresUnrelatedTraffic()
    {
        using var port = new Port([0x10, 3, 0x0b, 0x11, 0x42, 2, 3], [0x10, 3, 0x41, 0x10, 0x42, 2, 3]);
        var signal = new TaskCompletionSource<ReceiverSlotLink>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var input = new SlotLinkInput(port, 0xc548, link => signal.SetResult(link),
            () => true, TimeProvider.System);
        Assert.Equal(new ReceiverSlotLink(3, false), await signal.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        await input.DisposeAsync();
        Assert.Equal(Failure.None, await input.Completion);
        Assert.Equal(0, port.Writes);
        Assert.Equal(0, port.Outstanding);
        Assert.False(port.CanRead);
    }

    [Fact]
    public async Task PassiveSlotHandleStopsOnLostWatcherOrExcessiveTraffic()
    {
        using var port = new Port([0x10, 3, 0x41, 0x10, 0x42, 2, 3]);
        await using var denied = new SlotLinkInput(port, 0xc548, _ => Assert.Fail(), () => false, TimeProvider.System);
        Assert.Equal(Failure.PreviewDisabled, await denied.Completion.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.False(port.CanRead);
        using var noisy = new Port(Enumerable.Repeat(new byte[7], 257).ToArray());
        await using var burst = new SlotLinkInput(noisy, 0xc548, _ => Assert.Fail(), () => true, TimeProvider.System);
        Assert.Equal(Failure.Busy, await burst.Completion.WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, noisy.Writes);
        Assert.False(noisy.CanRead);
    }

    [Fact]
    public async Task SingleLongAudioStreamOnlyAcceptsTheLocalAddressAndReleasesReads()
    {
        var request = HidPlus.Request.Ping(20, 0xff);
        var frame = request.Data.ToArray();
        frame[4] = 4;
        using var primary = new Port(frame);
        await using var io = new HidPlusStreams(primary, 20, null, 0, () => true, 0xff, 0x0aaa);
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(HidPlus.Request.Ping(20, 1), default));
        Assert.Equal(0, primary.Writes);
        Assert.Equal(frame, (await io.ExchangeAsync(request, default)).ToArray());
        using var cancel = new CancellationTokenSource();
        var read = io.ExchangeAsync(request, cancel.Token);
        Assert.Equal(1, primary.Outstanding);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
        Assert.Equal(0, primary.Outstanding);
        await io.DisposeAsync();
        Assert.False(primary.CanRead);
    }

    [Fact]
    public async Task WatcherDenialDoesNotSendAndCancellationStopsBothReaders()
    {
        var request = HidPlus.Request.Ping(7, 2);
        using var first = new Port();
        using var second = new Port();
        bool enabled = false;
        await using var io = new HidPlusStreams(first, 7, second, 20, () => enabled, 2, 0xc52b);
        var denied = await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(request, default));
        Assert.Equal(Failure.PreviewDisabled, denied.Reason);
        Assert.Equal(0, first.Writes);
        enabled = true;
        using var stop = new CancellationTokenSource();
        var result = io.ExchangeAsync(request, stop.Token);
        Assert.Equal(2, first.Outstanding + second.Outstanding);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        Assert.Equal(0, first.Outstanding + second.Outstanding);
    }

    [Fact]
    public void DetailActionsOnlyOfferValidSlotsAndReflectCurrentGrants()
    {
        var receiver = KeyboardModes.Radio with { ReceiverSlots = 6, PreviewProtocol = true };
        var channel = new ChannelView(receiver, LinkState.Unknown, Failure.PreviewDisabled, [], [], false)
            { EnabledSlots = 0b001010 };
        var row = new DeviceRow(Assert.Single(DeviceLayout.Cards([channel], new())), DateTimeOffset.UtcNow);
        Assert.True(row.MultiSlot);
        Assert.False(row.SinglePreview);
        Assert.Equal(6, row.ReceiverChoices.Count);
        Assert.Equal(PreviewIntent.From(row.Card, 1), row.ReceiverChoices[0].Action);
        Assert.True(row.ReceiverChoices[0].Action.Enable);
        Assert.Equal([2, 4], row.ReceiverChoices.Where(s => s.Active).Select(s => s.Action.Slot));
        Assert.All(row.ReceiverChoices.Where(s => s.Active), s => Assert.False(s.Action.Enable));
    }
}
