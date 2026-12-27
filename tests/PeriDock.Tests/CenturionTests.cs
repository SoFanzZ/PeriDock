using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class CenturionTests
{
    [Theory]
    [InlineData(0x0af7, 4)]
    [InlineData(0x0b18, 2)]
    [InlineData(0x0b21, 7)]
    [InlineData(0x0b35, 6)]
    [InlineData(0x0b45, 5)]
    public async Task FeatureAndTransactionMustMatchTheReceiver(ushort pid, byte index)
    {
        var endpoint = HidReplay.At(0x046d, pid);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.True(target.RequiresPreview && endpoint.PollSensitive);
        Assert.Equal(DeviceKind.Headset, target.Kind);
        Assert.Equal(0xffa0, target.PortFor(StatusQuery.Battery).Page);
        Assert.Equal(0xff13, target.Companion!.Page);
        var first = HidCatalog.Request(target, StatusQuery.Battery);
        int start = pid == 0x0af7 ? 3 : 4;
        byte tag = first.Payload[start + 1];
        Assert.InRange(tag, (byte)1, (byte)9);
        Assert.Equal(3, first.ExchangeLimit);
        byte[] Pack(params byte[] payload)
        {
            var frame = new byte[64];
            frame[0] = (byte)(start == 3 ? 0x51 : 0x50);
            if (start == 4) frame[1] = 0x23;
            frame[start - 2] = (byte)(payload.Length + 1);
            payload.CopyTo(frame, start);
            return frame;
        }
        Assert.Equal(Pack(0, tag, 0, 3), first.Payload);
        Assert.False(first.IsReply(first.Payload));
        Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(() =>
            first.FollowUp!(Pack(0, tag, 2, 0, 1))).Reason);
        var second = first.FollowUp!(Pack(0, tag, 3, 0, 1));
        var third = second.FollowUp!(Pack(3, 0x10, 0, 6, 0, 0, tag, index, 0, 3));
        Assert.Null(third.FollowUp);
        var frame = Pack(3, 0x10, 0, 6, 0, index, tag, 44, 40, 2);
        Assert.False(second.IsReply(frame));
        Assert.True(third.IsReply(frame));
        var value = Assert.Single((await new HidReplay(frame).ReadAsync(endpoint)).Cells);
        Assert.Equal(ChargeState.Charging, value.Charge);
        Assert.Equal(pid == 0x0b21 ? 40 : 44, value.Percent);

        foreach (int position in Enumerable.Range(0, start + 7))
        {
            byte[] bad = frame.ToArray();
            bad[position] ^= 0x40;
            Assert.False(third.IsReply(bad));
            Assert.Empty((await new HidReplay(bad).ReadAsync(endpoint)).Cells);
        }
        foreach (byte level in new byte[] { 0, 101, 255 })
        {
            var failed = await new HidReplay(Pack(3, 0x10, 0, 6, 0, index, tag, level, level, 0)).ReadAsync(endpoint);
            Assert.Empty(failed.Cells);
        }
    }

    [Fact]
    public void UnverifiedPowerFlagDoesNotBecomeFull()
    {
        var result = Centurion.Decode(0x0af7, [0x51, 11, 0, 3, 0x10, 0, 6, 0, 4, 10, 100, 100, 3, .. new byte[51]], default);
        Assert.Equal(ChargeState.Unknown, Assert.Single(result.Cells).Charge);
        Assert.Throws<DeviceException>(() => Centurion.Request(0x0afe));
    }
}
