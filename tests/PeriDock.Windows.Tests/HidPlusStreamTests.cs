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
        public Action<ReadOnlyMemory<byte>>? Sent;
        public byte[]? Response;
        public override async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken token = default)
        {
            Outstanding++;
            try
            {
                if (Response == null && index >= reports.Length) await Task.Delay(Timeout.Infinite, token);
                var data = Response ?? reports[index++];
                Response = null;
                data.CopyTo(destination);
                return data.Length;
            }
            finally { Outstanding--; }
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken token = default)
        {
            Writes++;
            Sent?.Invoke(buffer);
            return ValueTask.CompletedTask;
        }
    }

    // End-to-end replay with synthetic Windows streams. Receiver-local and
    // device calls use different output collections on the same USB instance.
    private sealed class Transcript(Port main, Port auxiliary) : IStatusTransport, IHidPlusTransport
    {
        public Task<ReadOnlyMemory<byte>> QueryAsync(Endpoint endpoint, StatusQuery query, CancellationToken token)
            => throw new InvalidOperationException();

        public IHidPlusSession OpenHidPlus(Endpoint endpoint)
        {
            var target = HidCatalog.Match(endpoint)!;
            return new HidPlusStreams(main, target.Collection.InputLength, auxiliary, target.Companion!.InputLength,
                () => true, HidPlus.Address(endpoint, target), target.Collection.Pid, endpoint.AutomaticRead);
        }
    }

    [Theory]
    [InlineData(0xc539)]
    [InlineData(0xc53a)]
    [InlineData(0xc53d)]
    [InlineData(0xc53f)]
    [InlineData(0xc541)]
    [InlineData(0xc545)]
    [InlineData(0xc547)]
    [InlineData(0xc54d)]
    public async Task VerifiedSingleMouseUsesLocalShortCommandsThenOneAddressAndChecksIdentityAgain(int id)
    {
        var pid = (ushort)id;
        // Both MI0 and MI1 host mouse collections in published layouts.
        // None of the keyboard, media or secondary vendor ports is opened.
        bool legacy = id is 0xc539 or 0xc53f;
        int mi = legacy ? 1 : 0;
        var ports = new List<HidInterface>
        {
            new("short", 0x046d, pid, 1, 2, 0xff00, 1, 7, 7, 0) { DedicatedReport = 0x10 },
            new("long", 0x046d, pid, 1, 2, 0xff00, 2, 20, 20, 0) { DedicatedReport = 0x11 },
            new("pointer", 0x046d, pid, 1, mi, 1, 2, legacy ? 9 : 14, 0, 0),
            new("keyboard", 0x046d, pid, 1, 1 - mi, 1, 6, id == 0xc539 ? 9 : legacy ? 13 : 17, 2, 0),
            new("media", 0x046d, pid, 1, 1, 12, 1, 5, 0, 0),
            new("system", 0x046d, pid, 1, 1, 1, 0x80, 2, 0, 0)
        };
        if (legacy)
        {
            ports.Add(new("extra", 0x046d, pid, 1, 1, 0xffbc, 0x88, 2, 0, 0));
            ports.Add(new("vendor", 0x046d, pid, 1, 2, 0xff00, 4, 32, 32, 0));
        }
        var device = HidCatalog.Classify(new Endpoint(new("usb", LinkKind.Usb), "USB Receiver",
            DeviceKind.Other, LinkState.Unknown, Interfaces: ports)) with { AutomaticRead = true, RespondingToInput = true };
        Assert.True(device.AutoReadCandidate);
        using var main = new Port();
        using var auxiliary = new Port();
        var packets = new List<byte[]>();
        auxiliary.Sent = buffer =>
        {
            var packet = buffer.ToArray();
            packets.Add(packet);
            main.Response = packet[4] == 3
                ? [0x11, 0xff, 0x83, 0xb5, 3, 0x12, 0x34, 0x56, 0x78, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0]
                : [0x11, 0xff, 0x83, 0xb5, 0x20, 0, 1, 0x41, 0x12, 0, 0, 0x12, 0, 0, 0, 0, 0, 0, 0, 0];
        };
        main.Sent = buffer =>
        {
            var packet = buffer.ToArray();
            packets.Add(packet);
            byte[] payload = packets.Count switch
            {
                3 => [4, 0, packet[6]], // ping
                4 => [1, 0, 0], // device identity index
                5 or 11 => [1, 1, 2, 3, 4, 0, 4, 0x41, 0x12, 0, 0, 0, 0],
                6 => [2, 0, 0], // type index
                7 => [3, 0, 0], // mouse
                8 => [4, 0, 0], // unified battery index
                9 => [15, 2, 0], // levels and precision
                10 => [64, 4, 0],
                _ => throw new InvalidOperationException()
            };
            main.Response = new byte[20];
            packet.AsSpan(0, 4).CopyTo(main.Response);
            payload.CopyTo(main.Response, 4);
        };
        await using var reader = new HidBatteryAdapter(new Transcript(main, auxiliary), TimeProvider.System);
        var report = await reader.ReadAsync(device, default);
        Assert.Equal(64, Assert.Single(report.Cells).Percent);
        Assert.Equal(DeviceKind.Mouse, report.ReportedKind);
        Assert.NotNull(report.BindingToken);
        Assert.NotNull(report.PhysicalIdentity);
        Assert.Equal(2, auxiliary.Writes);
        Assert.Equal(9, main.Writes);
        Assert.Equal(new byte[] { 0x10, 0xff, 0x83, 0xb5, 3, 0, 0 }, packets[0]);
        Assert.Equal(new byte[] { 0x10, 0xff, 0x83, 0xb5, 0x20, 0, 0 }, packets[1]);
        Assert.All(packets.Skip(2), p =>
        {
            Assert.Equal(20, p.Length);
            Assert.Equal(0x11, p[0]);
            Assert.Equal(1, p[1]);
            Assert.NotEqual(0, p[3] & 15);
            Assert.False(p.AsSpan(7).ContainsAnyExcept((byte)0));
        });
        Assert.Equal(["0:1:0000", "0:0:0003", "1:0:0000", "0:0:0005", "2:2:0000",
            "0:0:1004", "4:0:0000", "4:1:0000", "1:0:0000"],
            packets.Skip(2).Select(p => $"{p[2]}:{p[3] >> 4}:{p[4]:X2}{p[5]:X2}"));
        Assert.False(main.CanRead || auxiliary.CanRead);
        Assert.Equal(0, main.Outstanding + auxiliary.Outstanding);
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
    public async Task AutomaticLightspeedRequiresTwoLocalChecksBeforeItsOnlyWirelessAddress()
    {
        var ping = HidPlus.Request.Ping(20, 1);
        var handshake = ping.Data.ToArray();
        handshake[4] = 4;
        var capacity = new byte[20];
        capacity[0] = 0x11;
        capacity[1] = 0xff;
        capacity[2] = 0x83;
        capacity[3] = 0xb5;
        capacity[4] = 3;
        capacity[10] = 1;
        var pairing = capacity.ToArray();
        pairing[4] = 0x20;
        pairing[7] = 0x41;
        pairing[8] = 2;
        pairing[11] = 2;
        using var primary = new Port(capacity, pairing, handshake);
        using var shortPort = new Port();
        await using var io = new HidPlusStreams(primary, 20, shortPort, 7, () => true, 1, 0xc539, automatic: true);
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(ping, default));
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(HidPlus.Request.FirstPairing(), default));
        Assert.Equal(0, primary.Writes + shortPort.Writes);
        Assert.Equal(capacity, (await io.ExchangeAsync(HidPlus.Request.ReceiverCapacity(), default)).ToArray());
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(ping, default));
        Assert.Equal(pairing, (await io.ExchangeAsync(HidPlus.Request.FirstPairing(), default)).ToArray());
        Assert.Equal(0, primary.Writes);
        Assert.Equal(2, shortPort.Writes);
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(HidPlus.Request.ReceiverCapacity(), default));
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(HidPlus.Request.Ping(20, 2), default));
        Assert.Equal(handshake, (await io.ExchangeAsync(ping, default)).ToArray());
        Assert.Equal(1, primary.Writes);
        Assert.Equal(0, primary.Outstanding + shortPort.Outstanding);
    }

    [Theory]
    [InlineData(0xc54f, 1, true)]
    [InlineData(0xc091, 255, true)]
    [InlineData(0xc539, 1, false)]
    [InlineData(0xc539, 2, true)]
    [InlineData(0xc548, 1, true)]
    public async Task ReceiverLocalGettersCannotBeSentToOtherProfilesOrManualReaders(int product, int slot, bool automatic)
    {
        using var primary = new Port();
        using var companion = new Port();
        await using var io = new HidPlusStreams(primary, 20, companion, 7, () => true, (byte)slot, (ushort)product, automatic);
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(HidPlus.Request.ReceiverCapacity(), default));
        await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(HidPlus.Request.FirstPairing(), default));
        Assert.Equal(0, primary.Writes + companion.Writes);
    }

    [Fact]
    public async Task ForeignClientResponseOnOtherCollectionStopsAutomaticSequence()
    {
        var request = HidPlus.Request.Ping(20, 1);
        var reply = request.Data.ToArray();
        reply[4] = 4;
        using var primary = new Port(reply);
        using var companion = new Port([0x10, 1, 1, 0x1d, 2, 3, 4]);
        await using var io = new HidPlusStreams(primary, 20, companion, 7, () => true, 1, 0xc54f, automatic: true);
        var error = await Assert.ThrowsAsync<DeviceException>(() => io.ExchangeAsync(request, default));
        Assert.Equal(Failure.Busy, error.Reason);
        Assert.Equal(1, primary.Writes);
        Assert.Equal(0, companion.Writes);
        Assert.Equal(0, primary.Outstanding + companion.Outstanding);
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
