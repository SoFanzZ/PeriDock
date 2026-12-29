using System.Buffers.Binary;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class HeadsetControllerTests
{
    private static byte[] Reply(string hex)
    {
        var frame = new byte[64];
        Convert.FromHexString(hex).CopyTo(frame, 0);
        return frame;
    }

    [Theory]
    [InlineData(0x373b, 0x1262)]
    [InlineData(0x373b, 0x12d4)]
    [InlineData(0x373b, 0x12d6)]
    [InlineData(0x3837, 0x6045)]
    [InlineData(0x291d, 0x385d)]
    public async Task UnlinkedHeadsetsDoNotReportCachedBattery(ushort vid, ushort pid)
    {
        var device = HidReplay.At(vid, pid);
        var target = HidCatalog.Match(device)!;
        Assert.Equal(0xff90, target.Collection.Page);
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(Reply("556501"), query.Payload);
        Assert.False(query.IsReply(query.Payload));
        Assert.Empty((await new HidReplay(query.Payload).ReadAsync(device)).Cells);
        var stale = await new HidReplay(Reply("55654B1A")).ReadAsync(device);
        Assert.Empty(stale.Cells);
        Assert.Equal(LinkState.Offline, stale.State);
        var ok = await new HidReplay(Reply("55654B03")).ReadAsync(device);
        Assert.Equal(75, Assert.Single(ok.Cells).Percent);
        Assert.Equal(ChargeState.Charging, ok.Cells[0].Charge);
        var zero = await new HidReplay(Reply("55654B00")).ReadAsync(device);
        if (pid == 0x385d)
        {
            Assert.Equal(ChargeState.Unknown, Assert.Single(zero.Cells).Charge);
            Assert.Equal(75, zero.Cells[0].Percent);
            Assert.Empty((await new HidReplay(Reply("5565010001")).ReadAsync(device)).Cells);
            Assert.Null(HidCatalog.Match(device with { Name = "MCHOSE S9 PRO" }));
            Assert.Null(HidCatalog.Match(device with { Name = "Fantech Harmony Pro" }));
        }
        else Assert.Empty(zero.Cells);
    }

    [Theory]
    [InlineData("55AA01000300010B01C300", 67, ChargeState.Charging)]
    [InlineData("55AA010103000422014065", 64, ChargeState.NotCharging)]
    public async Task McChecksCommandAndOptionalCheckByte(string data, int percent, ChargeState state)
    {
        var device = HidReplay.At(0x3837, 0x6011);
        var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
        Assert.Equal(Reply("55AA01000100010B"), request.Payload);
        Assert.False(request.IsReply(request.Payload));
        var frame = Reply(data);
        Assert.True(request.IsReply(frame));
        var result = await new HidReplay(frame).ReadAsync(device);
        Assert.Equal(percent, Assert.Single(result.Cells).Percent);
        Assert.Equal(state, result.Cells[0].Charge);
        frame[10]++;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(frame).ReadAsync(device)).Error);
    }

    [Theory]
    [InlineData("55AA01000300010B00C3", Failure.Disconnected)]
    [InlineData("55AA01000300010B014301", Failure.InvalidReport)]
    [InlineData("55AA0100FF00010B0143", Failure.InvalidReport)]
    [InlineData("55AA01000300010C0143", Failure.InvalidReport)]
    [InlineData("55AA01000300010B01FF", Failure.InvalidReport)]
    public async Task McNeverPublishesTruncatedWrongOrSleepingFrames(string data, Failure error)
    {
        var result = await new HidReplay(Reply(data)).ReadAsync(HidReplay.At(0x3837, 0x6011));
        Assert.Empty(result.Cells);
        Assert.Equal(error, result.Error);
    }

    [Theory]
    [InlineData(0x0a64)]
    [InlineData(0x0a73)]
    public async Task BragiRequiresAHeadsetReplyAndIgnoresReceiverAndPossiblePowerStatus(ushort pid)
    {
        var device = HidReplay.At(0x1b1c, pid);
        var target = HidCatalog.Match(device)!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(Capability.Percent, target.Capabilities);
        Assert.Equal(Reply("0209020F"), request.Payload);
        Assert.Null(request.FollowUp);
        Assert.False(request.IsReply(Reply("01000200")));
        Assert.False(request.IsReply(Reply("03010102")));
        Assert.Equal(Failure.Unsupported, (await new HidReplay(Reply("01010205")).ReadAsync(device)).Error);
        var frame = Reply("01010200");
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), 873);
        var level = Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells);
        Assert.Equal(87, level.Percent);
        Assert.Equal(ChargeState.Unknown, level.Charge);
        foreach (uint raw in new uint[] { 0, 1, 2, 3, 9, 1001, uint.MaxValue })
        {
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), raw);
            Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
        }
    }
}
