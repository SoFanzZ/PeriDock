using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DedicatedChannelTests
{
    [Theory]
    [InlineData(0x2b07, 0x2b11, DeviceKind.Keyboard)]
    [InlineData(0x1b65, 0x1b5e, DeviceKind.Mouse)]
    [InlineData(0x2b11, 0, DeviceKind.Keyboard)]
    public async Task SlipstreamValidatesIdentityAndTwoIdenticalReadings(ushort pid, int product, DeviceKind kind)
    {
        var endpoint = HidReplay.At(0x1b1c, pid);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.True(endpoint.PreviewProtocol);
        Assert.Equal(kind, endpoint.Kind);
        Assert.Equal(Capability.Percent, target.Capabilities);
        Assert.Equal(product == 0 ? LinkKind.Cable : LinkKind.Receiver, endpoint.Link);
        byte id = (byte)(product == 0 ? 0 : 1);
        byte[] Answer(int value) => [0, id, 2, 0, (byte)value, (byte)(value >> 8), .. new byte[59]];
        var first = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal((byte)0, first.ExpectedReport);
        Assert.Equal(product == 0 ? 2 : 3, first.ExchangeLimit);
        Assert.False(first.IsReply(first.Payload));
        if (id != 0)
        {
            Assert.Equal(new byte[] { 0, 9, 2, 0x12 }, first.Payload[..4]);
            Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(() =>
                first.FollowUp!(Answer(0x1090))).Reason);
            first = first.FollowUp!(Answer(product));
        }
        Assert.Equal(new byte[] { 0, (byte)(8 + id), 2, 15 }, first.Payload[..4]);
        Assert.False(first.Payload.AsSpan(4).ContainsAnyExcept((byte)0));
        Assert.Throws<DeviceException>(() => first.FollowUp!(Answer(3)));
        var last = first.FollowUp!(Answer(840));
        Assert.Equal(first.Payload, last.Payload);
        Assert.Null(last.FollowUp);
        Assert.Throws<DeviceException>(() => last.IsReply(Answer(830)));
        Assert.True(last.IsReply(Answer(840)));
        var cell = Assert.Single((await new HidReplay(Answer(840)).ReadAsync(endpoint)).Cells);
        Assert.Equal(84, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        Assert.Null(cell.SampledAt);
        Assert.False(last.IsReply(Answer(840).AsMemory(1)));
        Assert.Equal(Failure.InvalidReport, Slipstream.Decode(pid, Answer(1001), default).Error);
        Assert.Throws<DeviceException>(() => Slipstream.Request(0x1ba6));
    }

    [Theory]
    [InlineData(41, 1, ChargeState.Charging)]
    [InlineData(92, 2, ChargeState.Charging)]
    [InlineData(87, 0, ChargeState.Discharging)]
    [InlineData(100, 3, ChargeState.Unknown)]
    public async Task G735ChecksTheDedicatedCommandAndSoftwareTag(byte value, byte flag, ChargeState state)
    {
        var endpoint = HidReplay.At(0x046d, 0x0ad8);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.True(endpoint.PreviewProtocol && endpoint.PollSensitive);
        Assert.Equal(new StatusReportPair(0xf2, 0xf2), target.Reports);
        var root = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.False(root.IsReply(root.Payload));
        byte tag = root.Payload[17];
        byte[] Response(byte index, byte result) =>
            [0xf2, .. new byte[15], index, tag, result, 15, flag, .. new byte[250]];
        Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(() => root.FollowUp!(Response(0, 6))).Reason);
        var read = root.FollowUp!(Response(0, 2));
        var frame = Response(2, value);
        Assert.True(read.IsReply(frame));
        Assert.False(read.IsReply(frame.AsMemory(0, 270)));
        frame[17]++;
        Assert.False(read.IsReply(frame));
        frame[17]--;
        var cell = Assert.Single((await new HidReplay(frame).ReadAsync(endpoint)).Cells);
        Assert.Equal(value, cell.Percent);
        Assert.Equal(state, cell.Charge);
        Assert.Equal(Failure.Pending, CenturionF2.Decode(Response(2, 0), default).Error);
        Assert.Equal(Failure.InvalidReport, CenturionF2.Decode(Response(2, 101), default).Error);
    }
}
