using System.IO;
using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;
using PeriDock.Windows.Transport;

namespace PeriDock.Windows.Tests;

public sealed class HidTransactionTests
{
    private static readonly HidInterface Shared = new("test", 0x3554, 0xfa09, 1, 1, 0xff02, 2, 20, 20, 0);

    private sealed class Transcript(params byte[][] replies) : MemoryStream
    {
        private int index;
        public Exception? WriteError { get; init; }
        public Exception? ReadError { get; init; }
        public List<byte[]> Writes { get; } = [];
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ReadError != null) return ValueTask.FromException<int>(ReadError);
            if (index == replies.Length) return ValueTask.FromResult(0);
            byte[] frame = replies[index++];
            frame.CopyTo(buffer);
            return ValueTask.FromResult(frame.Length);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (WriteError != null) return ValueTask.FromException(WriteError);
            Writes.Add(buffer.ToArray());
            return ValueTask.CompletedTask;
        }
    }

    [Theory]
    [InlineData(LinkKind.Cable, 0x108b, 0xffb2)]
    [InlineData(LinkKind.NearLink, 0x108c, 0xffb3)]
    public async Task X1SkipsLoopbackAndOldSequenceWithoutWritingAgain(LinkKind link, ushort pid, ushort page)
    {
        var port = new HidInterface("sim", 0x373b, pid, 1, 2, page, 1, 64, 64, 0);
        var request = Evision.Request(link);
        var stale = request.Payload.ToArray();
        stale[1] ^= 1;
        stale[8] = 20;
        var current = request.Payload.ToArray();
        current[8] = 73;
        using var bus = new Transcript(request.Payload, stale, current);
        var reply = await WindowsHid.TransferAsync(bus, port, request, () => { }, default);
        Assert.Equal(current, reply.ToArray());
        Assert.Equal(request.Payload, Assert.Single(bus.Writes));
        Assert.Equal(73, Assert.Single(Evision.Decode(reply.Span, link, DateTimeOffset.UnixEpoch).Cells).Percent);

        using var loopback = new Transcript(Enumerable.Repeat(request.Payload, 16).ToArray());
        var error = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(loopback, port, request, () => { }, default));
        Assert.Equal(Failure.InvalidReport, error.Reason);
        Assert.Equal(ReadStage.Echo, error.Stage);
        Assert.Single(loopback.Writes);
    }

    [Fact]
    public async Task AlphaBatteryEchoCannotHideALaterAnswerOrTriggerARetry()
    {
        var port = new HidInterface("alpha", 0x0951, 0x1743, 1, 3, 0xff43, 0x0202, 31, 31, 0);
        var target = new HidTarget(HidProtocol.CloudAlpha, port, "Cloud Alpha", Vendor.Other,
            DeviceKind.Headset, LinkKind.Receiver);
        var request = HyperX.Request(target);
        var probe = request.Payload;
        var query = request.FollowUp!(probe).Payload;
        var response = query.ToArray();
        response[3] = 53;
        using var bus = new Transcript(probe, query, response);
        var level = await WindowsHid.TransferAsync(bus, port, request, () => { }, default);
        Assert.Equal(response, level.ToArray());
        Assert.Collection(bus.Writes, first => Assert.Equal(probe, first), second => Assert.Equal(query, second));
        var offline = probe.ToArray();
        offline[3] = 1;
        using var disconnected = new Transcript(offline);
        Assert.Equal(Failure.Disconnected, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(disconnected, port, request, () => { }, default))).Reason);
        Assert.Single(disconnected.Writes);
    }

    [Fact]
    public async Task OneShortFrameIsDiscardedWithoutResendingOrStitchingFrames()
    {
        var port = new HidInterface("sim", 0x373b, 0x108b, 1, 2, 0xffb2, 1, 64, 64, 0);
        var request = Evision.Request(LinkKind.Cable);
        var current = request.Payload.ToArray();
        current[8] = 64;
        var partial = current[..10];
        partial[8] = 82;
        using var bus = new Transcript(partial, current);
        var counters = new HidTraffic();
        var reply = await WindowsHid.TransferAsync(bus, port, request, () => { }, default, traffic: counters);
        Assert.Equal(1, counters.Writes);
        Assert.Equal(0, counters.FeatureGets);
        Assert.Equal(current, reply.ToArray());
        Assert.Single(bus.Writes);
        using var bad = new Transcript(partial, partial, current);
        var error = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(bad, port, request, () => { }, default));
        Assert.Equal((Failure.InvalidReport, ReadStage.Receive), (error.Reason, error.Stage));
        Assert.Single(bad.Writes);
    }

    [Fact]
    public async Task FailedStreamOperationsKeepTheirReasonAndIndicateWhichDirectionFailed()
    {
        var port = new HidInterface("sim", 0x373b, 0x108b, 1, 2, 0xffb2, 1, 64, 64, 0);
        var request = Evision.Request(LinkKind.Cable);
        using var blocked = new Transcript { WriteError = new UnauthorizedAccessException() };
        var send = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(blocked, port, request, () => { }, default));
        Assert.Equal((Failure.AccessDenied, ReadStage.Send), (send.Reason, send.Stage));
        Assert.Empty(blocked.Writes);
        using var removed = new Transcript { ReadError = new IOException("sim", unchecked((int)0x8007048F)) };
        var receive = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(removed, port, request, () => { }, default));
        Assert.Equal((Failure.Disconnected, ReadStage.Receive), (receive.Reason, receive.Stage));
        Assert.Single(removed.Writes);
    }

    [Fact]
    public async Task Retro87AsksForBatteryOnlyAfterThisReceiversPositiveLinkReply()
    {
        var port = new HidInterface("sim", 0x2dc8, 0x202e, 1, 2, 0xffa0, 1, 64, 64, 0);
        var pair = new StatusReportPair(0x81, 2);
        byte[] Frame(byte command, byte length, byte content) =>
            [2, 4, 3, command, length, 0, 0, 0, 0, 0, content, .. new byte[53]];
        var battery = Frame(10, 6, 96);
        using var io = new Transcript(Frame(9, 16, 1), battery, Frame(11, 1, 1), Frame(9, 16, 2), battery);
        int checks = 0;
        var read = await WindowsHid.TransferAsync(io, port, Retro87.Request(true), () => checks++, default, pair);
        Assert.Equal(battery, read.ToArray());
        Assert.Equal(2, checks);
        Assert.Collection(io.Writes,
            q => Assert.Equal(new byte[] { 0x81, 4, 11 }, q[..3]),
            q => Assert.Equal(new byte[] { 0x81, 4, 10 }, q[..3]));
        Assert.All(io.Writes, q => Assert.All(q[3..], b => Assert.Equal(0, b)));
        foreach (var (frame, failure) in new[]
        {
            (Frame(11, 1, 0), Failure.Disconnected),
            (Frame(11, 1, 2), Failure.InvalidReport),
            (Frame(11, 1, 1), Failure.Disconnected)
        })
        {
            if (frame[10] == 1) frame[2] = 0xc0;
            using var link = new Transcript(frame, battery);
            var error = await Assert.ThrowsAsync<DeviceException>(() =>
                WindowsHid.TransferAsync(link, port, Retro87.Request(true), () => { }, default, pair));
            Assert.Equal(failure, error.Reason);
            Assert.Single(link.Writes);
        }
    }

    [Fact]
    public async Task G735OnlyFollowsItsOwnDiscoveryAndNeverAnswersTheError()
    {
        var port = new HidInterface("sim", 0x046d, 0x0ad8, 1, 0, 0xff03, 1, 271, 271, 271);
        var request = CenturionF2.Request();
        byte tag = request.Payload[17];
        var pair = new StatusReportPair(0xf2, 0xf2);
        static byte[] Pack(byte id, byte fn, byte value) => [0xf2, .. new byte[15], id, fn, value, .. new byte[252]];
        var root = Pack(0, tag, 2);
        var level = Pack(2, tag, 90);
        using var good = new Transcript(request.Payload, Pack(0, 0, 2), root, root, level);
        var data = await WindowsHid.TransferAsync(good, port, request, () => { }, default, pair);
        Assert.Equal(level, data.ToArray());
        Assert.Equal(2, good.Writes.Count);
        Assert.Equal(new byte[] { 0, tag, 1, 4 }, good.Writes[0][16..20]);
        Assert.Equal(new byte[] { 2, tag, 0, 0 }, good.Writes[1][16..20]);
        using var error = new Transcript(Pack(0xff, 0, tag), root, level);
        Assert.Equal(Failure.Unsupported, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(error, port, request, () => { }, default, pair))).Reason);
        Assert.Single(error.Writes);
    }

    [Fact]
    public async Task SlipstreamStopsOnFirstConflictOrUnrelatedMouse()
    {
        var port = new HidInterface("sim", 0x1b1c, 0x2b07, 1, 1, 0xff42, 1, 65, 65, 0);
        var request = Slipstream.Request(port.Pid);
        static byte[] Reply(byte source, int data) => [0, source, 2, 0, (byte)data, (byte)(data >> 8), .. new byte[59]];
        var keyboard = Reply(1, 0x2b11);
        var level = Reply(1, 770);
        using var ok = new Transcript(Reply(0, 0x2b07), keyboard, level, level);
        Assert.Equal(level, (await WindowsHid.TransferAsync(ok, port, request, () => { }, default)).ToArray());
        Assert.Equal(new byte[] { 18, 15, 15 }, ok.Writes.Select(w => w[3]));
        using var changed = new Transcript(keyboard, level, Reply(1, 120), level);
        Assert.Equal(Failure.InvalidReport, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(changed, port, request, () => { }, default))).Reason);
        Assert.Equal(3, changed.Writes.Count);
        using var mouse = new Transcript(Reply(1, 0x1b5e), keyboard, level, level);
        Assert.Equal(Failure.Unsupported, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(mouse, port, request, () => { }, default))).Reason);
        Assert.Single(mouse.Writes);
    }

    [Fact]
    public async Task CenturionVerifiesBothEndpointsBeforeRequestingTheLevel()
    {
        var port = new HidInterface("sim", 0x046d, 0x0b21, 1, 3, 0xffa0, 1, 64, 64, 0);
        var request = Centurion.Request(port.Pid);
        var pair = new StatusReportPair(0x50, 0x50);
        byte id = request.Payload[5], via = (byte)(id | 0x10);
        byte[] Pack(params byte[] data) => [0x50, 0x23, (byte)(data.Length + 1), 0, .. data, .. new byte[60 - data.Length]];
        var bridge = Pack(0, id, 3, 0, 1);
        var feature = Pack(3, 0x10, 0, 6, 0, 0, id, 7, 0, 3);
        var level = Pack(3, 0x10, 0, 6, 0, 7, id, 0x59, 0x5a, 2);
        var other = level.ToArray();
        other[10] = (byte)(id + 1);
        using var io = new Transcript(request.Payload, bridge, Pack(3, via), level, feature,
            feature, other, Pack(3, via), level);
        int checks = 0;
        var read = await WindowsHid.TransferAsync(io, port, request, () => checks++, default, pair);
        Assert.Equal(level, read.ToArray());
        Assert.Equal(3, checks);
        Assert.Collection(io.Writes, a => Assert.Equal(Pack(0, id, 0, 3), a),
            b => Assert.Equal(Pack(3, via, 0, 5, 0, 0, id, 1, 4), b),
            c => Assert.Equal(Pack(3, via, 0, 3, 0, 7, id), c));
        foreach (var (stop, error) in new[]
                 {
                     (Pack(3, 0x10, 0, 6, 0, 0, id, 4, 0, 3), Failure.Unsupported),
                     (Pack(3, 0, 0, 0), Failure.Disconnected),
                     (Pack(0xff, 3, via, 5), Failure.Unsupported),
                     (Pack(3, 0x10, 0, 5, 0, 0xff, 0, id, 5), Failure.Unsupported)
                 })
        {
            using var busy = new Transcript(bridge, stop, feature, level);
            var ex = await Assert.ThrowsAsync<DeviceException>(() =>
                WindowsHid.TransferAsync(busy, port, request, () => { }, default, pair));
            Assert.Equal(error, ex.Reason);
            Assert.Equal(2, busy.Writes.Count);
        }
        using var changed = new Transcript(bridge, feature, level);
        var stopped = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(changed, port, request, () =>
            {
                if (changed.Writes.Count == 2) throw new DeviceException(Failure.PreviewDisabled);
            }, default, pair));
        Assert.Equal(Failure.PreviewDisabled, stopped.Reason);
        Assert.Equal(2, changed.Writes.Count);
        using var bounded = new Transcript(bridge, feature, level);
        await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(bounded, port, request with { ExchangeLimit = 4 }, () => { }, default, pair));
        Assert.Empty(bounded.Writes);
    }

    [Fact]
    public async Task CloudIIIWaitsPastAnEmptySleepAnswerWithoutRepeatingTheCommand()
    {
        var port = new HidInterface("cloud", 0x03f0, 0x05b7, 1, 3, 0xff13, 1, 62, 62, 0);
        var target = new HidTarget(HidProtocol.CloudIII, port, "HyperX Cloud III Wireless",
            Vendor.Other, DeviceKind.Headset, LinkKind.Receiver);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        byte[] online = new byte[62], empty = new byte[62], measured = new byte[62];
        online[0] = empty[0] = measured[0] = 0x66;
        online[1] = 0x82;
        online[2] = 1;
        empty[1] = measured[1] = 0x89;
        measured[2] = 0x0f;
        measured[3] = 0x71;
        measured[4] = 43;
        using var io = new Transcript(online, empty, measured);
        var result = await WindowsHid.TransferAsync(io, port, request, () => { }, default);
        Assert.Equal(measured, result.ToArray());
        Assert.Equal([0x82, 0x89], io.Writes.Select(packet => (int)packet[1]));
    }

    [Fact]
    public async Task AsymmetricReportsCannotBeReversedOrUseAnAlternateCommand()
    {
        var port = new HidInterface("test", 0x391d, 0x1a23, 1, 1, 0xffc1, 1, 64, 64, 0);
        var pair = new StatusReportPair(0xb3, 0xb4);
        var request = Keychron.Power();
        var reply = request.Payload.ToArray();
        reply[0] = 0xb4;
        reply[20] = 34;
        using var io = new Transcript(request.Payload, reply);
        var any = request with { IsReply = _ => true };
        var wrong = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(io, port, any, () => { }, default, new(0xb5, 0xb4)));
        Assert.Equal(Failure.Unsupported, wrong.Reason);
        Assert.Empty(io.Writes);
        var result = await WindowsHid.TransferAsync(io, port, any, () => { }, default, pair);
        Assert.Equal(reply, result.ToArray());
        Assert.Equal(request.Payload, Assert.Single(io.Writes));
    }

    [Fact]
    public async Task Node75DiagnosticNeverWritesOrAssumesThatANegativeReplyIsABattery()
    {
        var rejected = new byte[65];
        Convert.FromHexString("00AA04FF1010000000").CopyTo(rejected, 0);
        var push = new byte[65];
        Convert.FromHexString("00FAFB07000138").CopyTo(push, 0);
        using var io = new Transcript(rejected, push);
        Assert.Equal(new Node75Evidence(Node75Result.Unrecognized),
            await WindowsHid.InspectNode75Async(io, () => true, default));
        Assert.Empty(io.Writes);
        using var heard = new Transcript(push);
        Assert.Equal(new Node75Evidence(Node75Result.PushCandidate, 56),
            await WindowsHid.InspectNode75Async(heard, () => true, default));
        Assert.Empty(heard.Writes);
    }

    [Fact]
    public async Task Node75ListenerDropsPartialDataAndChecksWatchOnBothSidesOfTheRead()
    {
        using var stopped = new Transcript(new byte[65]);
        int checks = 0;
        Assert.Equal(Failure.PreviewDisabled, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.InspectNode75Async(stopped, () => ++checks == 1, default))).Reason);
        Assert.Equal(2, checks);
        using var truncated = new Transcript(new byte[64]);
        Assert.Equal(Failure.InvalidReport, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.InspectNode75Async(truncated, () => true, default))).Reason);
        using var closed = new Transcript();
        Assert.Equal(Failure.Disconnected, (await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.InspectNode75Async(closed, () => true, default))).Reason);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            WindowsHid.InspectNode75Async(closed, () => true, new CancellationToken(true)));
        Assert.Empty(stopped.Writes);
        Assert.Empty(truncated.Writes);
        Assert.Empty(closed.Writes);
    }

    [Fact]
    public void Node75ArrayCannotBeAnOrdinaryInputDescriptor()
    {
        var field = new NativeDevices.ValueCaps { Page = 1, Usage = 2, Bits = 8, Count = 64 };
        Assert.True(NativeDevices.IsNode75Field(field));
        Assert.False(NativeDevices.IsNode75Field(field with { Page = 7 }));
        Assert.False(NativeDevices.IsNode75Field(field with { Usage = 6 }));
        Assert.False(NativeDevices.IsNode75Field(field with { Count = 63 }));
        Assert.False(NativeDevices.IsNode75Field(field with { Bits = 1 }));
        Assert.False(NativeDevices.IsNode75Field(field with { Report = 1 }));
        Assert.False(NativeDevices.IsNode75Field(field with { IsAlias = 1 }));
        Assert.False(NativeDevices.IsNode75Field(field with { IsRange = 1 }));
    }

    [Theory]
    [InlineData(3, 0xd064, 1, true)]
    [InlineData(8, 0xd060, 1, true)]
    [InlineData(13, 0xd062, 1, true)]
    [InlineData(3, 0x1260, 1, false)]
    [InlineData(3, 0xd061, 1, false)]
    [InlineData(8, 0xd060, 0, false)]
    [InlineData(13, 0xd062, 2, false)]
    [InlineData(13, 0xd062, 1, false, true)]
    public async Task KeychronChecksSingleMouseBeforeAskingForUnaddressedPower(
        int offset, int pid, int state, bool query, bool duplicate = false)
    {
        var port = new HidInterface("test", 0x3434, 0xd026, 1, 1, 0xffc1, 1, 64, 64, 0);
        var target = new HidTarget(HidProtocol.Keychron8K, port, "test", Vendor.Other, DeviceKind.Mouse, LinkKind.Receiver);
        var slots = new byte[64];
        slots[0] = 0xb6;
        slots[1] = 3;
        slots[offset] = slots[offset + 1] = 0x34;
        slots[offset + 2] = (byte)pid;
        slots[offset + 3] = (byte)(pid >> 8);
        slots[offset + 4] = (byte)state;
        if (duplicate) slots.AsSpan(offset, 5).CopyTo(slots.AsSpan(3));
        var old = new byte[64];
        old[0] = 0xb4;
        old[1] = 6;
        old[20] = 72;
        var status = old.ToArray();
        status[20] = 66;
        using var io = new Transcript(old, slots, slots, status);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        var task = WindowsHid.TransferAsync(io, port, request, () => { }, default);
        if (query)
        {
            Assert.Equal(66, (await task).Span[20]);
            Assert.Equal(["B503", "B306"], io.Writes.Select(p => Convert.ToHexString(p.AsSpan(0, 2))));
        }
        else
        {
            await Assert.ThrowsAsync<DeviceException>(() => task);
            Assert.Equal(0xb5, Assert.Single(io.Writes)[0]);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(255)]
    public async Task Haste2RequiresPositiveLinkAndSkipsQueuedLevelsAndLighting(int state)
    {
        var port = new HidInterface("test", 0x03f0, 0x0f98, 1, 2, 0xff00, 1, 64, 64, 64);
        var target = new HidTarget(HidProtocol.Haste2, port, "test", Vendor.Other, DeviceKind.Mouse, LinkKind.Receiver);
        var old = new byte[64];
        old[0] = 0x51;
        old[1] = 2;
        old[2] = 40;
        var actual = old.ToArray();
        actual[2] = 73;
        var ack = new byte[64];
        ack[0] = 0x53;
        ack[1] = 1;
        ack[2] = (byte)state;
        var lighting = old.ToArray();
        lighting[0] = 0x45;
        using var io = new Transcript(old, ack, lighting, actual);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        var task = WindowsHid.TransferAsync(io, port, request, () => { }, default);
        if (state == 1)
        {
            Assert.Equal(actual, (await task).ToArray());
            Assert.Equal(2, io.Writes.Count);
            Assert.Equal(new byte[] { 0x50, 2 }, io.Writes[1][..2]);
        }
        else
        {
            var ex = await Assert.ThrowsAsync<DeviceException>(() => task);
            Assert.Equal(state == 0 ? Failure.Disconnected : Failure.InvalidReport, ex.Reason);
            Assert.Single(io.Writes);
        }
        Assert.All(io.Writes, packet => Assert.All(packet[2..], b => Assert.Equal(0, b)));
        Assert.Equal(new byte[] { 0x52, 1 }, io.Writes[0][..2]);
    }

    private static byte[] Packet(params byte[] head)
    {
        var data = new byte[20];
        head.CopyTo(data, 0);
        data[19] = unchecked((byte)head.Sum(x => x));
        return data;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Aula8KOnlyQueriesAfterAnAwakeHeartbeat(bool online)
    {
        var port = new HidInterface("test", 0x320f, 0x22a0, 0, 1, 0xff1c, 0x92, 64, 64, 0);
        var link = new byte[64];
        link[0] = 4;
        link[1] = link[3] = 0xaa;
        link[8] = online ? (byte)0xff : (byte)0;
        var status = new byte[64];
        status[0] = 4;
        status[3] = 0x1a;
        status[8] = 88;
        using var stream = new Transcript(status, link, status);
        var request = BoardStatus.Request(HidProtocol.Aula8K);
        var operation = WindowsHid.TransferAsync(stream, port, request, () => { }, default);
        if (online)
        {
            Assert.Equal(status, (await operation).ToArray());
            Assert.Equal(new byte[] { 4, 0, 0, 0x1a }, Assert.Single(stream.Writes)[..4]);
        }
        else
        {
            var error = await Assert.ThrowsAsync<DeviceException>(() => operation);
            Assert.Equal(Failure.Disconnected, error.Reason);
            Assert.Empty(stream.Writes);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReorderedAndUnrelatedPacketsAreNeverPublishedBeforeIdentity(bool push)
    {
        var ack = Packet(0x13, 5, 1, 0, 10, 3, 0, 0, 0, 1, push ? (byte)0x58 : (byte)0xdf, 1);
        var old = Packet(0x13, 10, 1, 0, 4, 5, 95);
        var unrelated = Packet(0x13, 10, 1, 0, 4, 2, 1);
        var expected = push ? Packet(0x13, 10, 1, 0, 4, 5, 62) : Packet(0x13, 0x4a, 1, 0, 2, 79);
        using var io = new Transcript(old, ack, unrelated, expected);
        var request = ByKeyboard.Request(HidProtocol.ByShared);
        var response = await WindowsHid.TransferAsync(io, Shared, request, () => { }, default);
        Assert.Equal(expected, response.ToArray());
        Assert.Equal(push ? 1 : 2, io.Writes.Count);
        Assert.Equal(5, io.Writes[0][1]);
        if (!push) Assert.Equal(0x4a, io.Writes[1][1]);
        using var stale = new Transcript(old, expected);
        var error = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(stale, Shared, request, () => { }, default));
        Assert.Equal(Failure.Disconnected, error.Reason);
        Assert.Single(stale.Writes);
    }

    [Fact]
    public async Task CheckConsentAgainBetweenIdentityAndSecondCommand()
    {
        using var io = new Transcript(Packet(0x13, 5, 1, 0, 10, 3, 0, 0, 0, 1, 0xdf, 1));
        var request = ByKeyboard.Request(HidProtocol.ByShared);
        var error = await Assert.ThrowsAsync<DeviceException>(() =>
            WindowsHid.TransferAsync(io, Shared, request, () =>
            {
                if (io.Writes.Count > 0) throw new DeviceException(Failure.PreviewDisabled);
            }, default));
        Assert.Equal(Failure.PreviewDisabled, error.Reason);
        Assert.Single(io.Writes);
    }

    [Fact]
    public async Task BoundedPassiveReadsNeverCallWriteEvenOnNoiseOrTruncation()
    {
        var collection = Shared with { InputLength = 19, OutputLength = 0, Page = 0xff00 };
        var noise = new byte[19];
        var signal = new byte[19];
        signal[0] = 7;
        var request = Rapoo.Listen();
        Assert.False(WindowsHid.Fits(collection, request with { Payload = [1] }));
        using var io = new Transcript(noise, signal);
        var value = await WindowsHid.TransferAsync(io, collection, request, () => { }, default);
        Assert.Empty(io.Writes);
        Assert.Equal(signal, value.ToArray());
        foreach (var replies in new[] { new[] { new byte[3] }, Enumerable.Repeat(noise, 17).ToArray() })
        {
            using var stream = new Transcript(replies);
            var ex = await Assert.ThrowsAsync<DeviceException>(() =>
                WindowsHid.TransferAsync(stream, collection, request, () => { }, default));
            Assert.Equal(Failure.InvalidReport, ex.Reason);
            Assert.Empty(stream.Writes);
        }
    }
}
