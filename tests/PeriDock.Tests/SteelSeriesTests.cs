using PeriDock.Adapters.Hid;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class SteelSeriesTests
{
    private static byte[] Frame(string hex, int size = 65)
    {
        var reply = new byte[size];
        Convert.FromHexString(hex).CopyTo(reply, 0);
        return reply;
    }

    [Theory]
    [InlineData(0x1838, "00D20A", 45, ChargeState.NotCharging)]
    [InlineData(0x183a, "00928B", 50, ChargeState.Charging)]
    [InlineData(0x1646, "00928E", 65, ChargeState.Charging)]
    [InlineData(0x1848, "00D215", 100, ChargeState.NotCharging)]
    [InlineData(0x1890, "00D20123", 35, ChargeState.Charging)]
    [InlineData(0x1890, "00D20264", 100, ChargeState.Full)]
    [InlineData(0x22a7, "00B0004A03", 74, ChargeState.NotCharging)]
    [InlineData(0x22a5, "00B0000402", 4, ChargeState.Charging)]
    [InlineData(0x2269, "00B003003201", 50, ChargeState.Charging)]
    [InlineData(0x2264, "00B003004900", 73, ChargeState.NotCharging)]
    public async Task StatusDependsOnExactFamilyAndCable(int pid, string hex, int level, ChargeState charge)
    {
        var device = HidReplay.At(0x1038, (ushort)pid);
        var target = HidCatalog.Match(device)!;
        Assert.True(device.PreviewProtocol);
        Assert.Equal(pid is 0x183a or 0x1646 ? LinkKind.Cable : LinkKind.Receiver, device.Link);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        var reply = Frame(hex);
        Assert.True(request.IsReply(reply));
        Assert.Equal(Frame(hex[..4]), request.Payload);
        Assert.False(request.IsReply(reply.AsMemory(1)));
        Assert.False(request.IsReply(Frame("004501")));
        var result = await new HidReplay(reply).ReadAsync(device);
        Assert.Equal(level, Assert.Single(result.Cells).Percent);
        Assert.Equal(charge, result.Cells[0].Charge);
        reply[1]++;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(reply).ReadAsync(device)).Error);
    }

    [Theory]
    [InlineData(0x1838, "0040FF", Failure.Disconnected)]
    [InlineData(0x1878, "00D200", Failure.Disconnected)]
    [InlineData(0x1838, "00D216", Failure.InvalidReport)]
    [InlineData(0x1890, "00D20000", Failure.Disconnected)]
    [InlineData(0x1890, "00D200FF", Failure.Pending)]
    [InlineData(0x1890, "00D20623", Failure.InvalidReport)]
    [InlineData(0x22a1, "00B0005000", Failure.Disconnected)]
    [InlineData(0x226d, "00B002003A01", Failure.Disconnected)]
    [InlineData(0x226d, "00B00300FF00", Failure.InvalidReport)]
    [InlineData(0x230a, "00B0000002025050", Failure.Disconnected)]
    [InlineData(0x230a, "00B0000003035069", Failure.InvalidReport)]
    [InlineData(0x230a, "00B00000FF035050", Failure.InvalidReport)]
    [InlineData(0x220e, "00B0010201", Failure.Disconnected)]
    [InlineData(0x220e, "00B0030501", Failure.InvalidReport)]
    public async Task NeverReusesIdleOrMalformedReports(int pid, string hex, Failure expected)
    {
        var result = await new HidReplay(Frame(hex)).ReadAsync(HidReplay.At(0x1038, (ushort)pid));
        Assert.Equal(expected, result.Error);
        Assert.Empty(result.Cells);
    }

    [Theory]
    [InlineData(0x230a)]
    [InlineData(0x2317)]
    public void DockedEarIsRetiredAndCaseIsNotInvented(int pid)
    {
        var device = HidReplay.At(0x1038, (ushort)pid);
        var target = HidCatalog.Match(device)!;
        Assert.Equal(Capability.MultipleCells | Capability.Percent, target.Capabilities);
        var clock = new Clock();
        var samples = new Telemetry(time: clock);
        ChannelView Apply(string hex)
        {
            clock.Advance();
            var now = clock.GetUtcNow();
            var value = SteelSeries.Decode(target, Frame(hex), now);
            Assert.True(value.IsSnapshot);
            Assert.True(samples.Apply(value, now));
            return samples.View(device, false, now);
        }
        var pair = Apply("00B0000003033156");
        Assert.Equal(49, pair.Percent);
        Assert.Equal(2, pair.Current.Count);
        var right = Apply("00B000000203003F");
        Assert.Equal(63, right.Percent);
        Assert.Equal(BatteryPosition.Right, Assert.Single(right.Current).Value.Position);
        var left = Apply("00B00000030219FF");
        Assert.Equal(25, left.Percent);
        Assert.Equal(BatteryPosition.Left, Assert.Single(left.Current).Value.Position);
        Assert.All(left.Last, x => Assert.Equal(ChargeState.Unknown, x.Value.Charge));
        Assert.DoesNotContain(left.Last, x => x.Value.Position == BatteryPosition.Case);
    }

    [Fact]
    public async Task ADiscreteHeadsetNeverReportsPercentages()
    {
        var endpoint = HidReplay.At(0x1038, 0x220e);
        var result = await new HidReplay(Frame("00B0030301")).ReadAsync(endpoint);
        Assert.Null(Assert.Single(result.Cells).Percent);
        Assert.Equal(BatteryTier.High, result.Cells[0].Tier);
        Assert.Equal(ChargeState.Charging, result.Cells[0].Charge);
    }

    [Theory]
    [InlineData(0x2270)]
    [InlineData(0x2290)]
    public async Task BaseStationDoesNotPublishTheSpareBatteryOrRoundUp(int pid)
    {
        var device = HidReplay.At(0x1038, (ushort)pid);
        var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
        Assert.Equal(Frame("01B0", 64), request.Payload);
        Assert.False(request.IsReply(Frame("07B764", 64)));
        var frame = Frame("01B0", 64);
        frame[6] = 99;
        frame[14] = 8;
        frame[15] = 2;
        var result = await new HidReplay(frame).ReadAsync(device);
        Assert.Equal(99, Assert.Single(result.Cells).Percent);
        Assert.Equal(ChargeState.Charging, result.Cells[0].Charge);
        frame[14] = 1;
        Assert.Equal(Failure.Disconnected, (await new HidReplay(frame).ReadAsync(device)).Error);
    }
}
