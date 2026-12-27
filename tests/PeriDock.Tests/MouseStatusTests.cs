using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class MouseStatusTests
{
    [Fact]
    public async Task InphicOnlyListensOnTheFiveByteVendorCollection()
    {
        var endpoint = HidReplay.At(0x1d57, 0xfa65);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.True(target.RequiresPreview && endpoint.ListenOnly);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Listen, request.Exchange);
        Assert.Empty(request.Payload);
        Assert.Null(request.FollowUp);
        Assert.Equal(5, request.ReplyLength);
        Assert.False(request.IsReply(new byte[] { 4, 0x76, 0x41, 3, 84 }));
        Assert.False(request.IsReply(new byte[] { 3, 0x76, 0x42, 1, 85 }));
        Assert.False(request.IsReply(new byte[] { 3, 0x76, 0x41, 1 }));
        Assert.Null(HidCatalog.Match(endpoint with { Name = "ATTACK SHARK X8 PRO" }));
        Assert.Null(HidCatalog.Match(endpoint with
        {
            Interfaces = [target.Collection with { Page = 10, Usage = 0 }, target.Companion!]
        }));
        foreach (var (flag, value, charge) in new[] { (1, 85, ChargeState.Discharging),
                     (3, 84, ChargeState.Charging), (2, 100, ChargeState.Unknown) })
        {
            var packet = new byte[] { 3, 0x76, 0x41, (byte)flag, (byte)value };
            Assert.True(request.IsReply(packet));
            var cell = Assert.Single((await new HidReplay(packet).ReadAsync(endpoint)).Cells);
            Assert.Equal(value, cell.Percent);
            Assert.Equal(charge, cell.Charge);
            Assert.Equal(Origin.PassiveHid, cell.Source);
        }
        Assert.Empty((await new HidReplay([3, 0x76, 0x41, 1, 0]).ReadAsync(endpoint)).Cells);
        Assert.Empty((await new HidReplay([3, 0x76, 0x41, 3, 101]).ReadAsync(endpoint)).Cells);
    }

    [Theory]
    [InlineData(0, 31, ChargeState.Discharging)]
    [InlineData(1, 22, ChargeState.Charging)]
    [InlineData(2, 100, ChargeState.Full)]
    [InlineData(2, 97, ChargeState.Unknown)]
    [InlineData(1, 100, ChargeState.Charging)]
    public async Task HecateDistinguishesHeartbeatStatusAndElectricalState(byte flag, byte level, ChargeState charge)
    {
        var endpoint = HidReplay.At(0x35bb, 0xd00b);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.True(target.RequiresPreview);
        Assert.Equal(new StatusReportPair(4, 4), target.Reports);
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Output, query.Exchange);
        Assert.Equal(64, query.Payload.Length);
        Assert.Equal(new byte[] { 4, 0, 0, 0x1a }, query.Payload[..4]);
        Assert.All(query.Payload[4..], value => Assert.Equal(0, value));
        Assert.False(query.IsReply(query.Payload));
        var data = query.Payload.ToArray();
        data[1] = data[3] = 0xaa;
        data[8] = 255;
        Assert.False(query.IsReply(data));
        data[1] = 0;
        data[3] = 0x1a;
        data[8] = level;
        data[9] = flag;
        Assert.True(query.IsReply(data));
        var cell = Assert.Single((await new HidReplay(data).ReadAsync(endpoint)).Cells);
        Assert.Equal(level, cell.Percent);
        Assert.Equal(charge, cell.Charge);
        data[8] = 0;
        Assert.Empty((await new HidReplay(data).ReadAsync(endpoint)).Cells);
        data[8] = 128;
        Assert.Empty((await new HidReplay(data).ReadAsync(endpoint)).Cells);
    }

    [Fact]
    public async Task MatchingCompXDevicesDoNotInheritUnprovenChargingOrIdentity()
    {
        var receiver = HidReplay.At(0x35bb, 0xd3fb);
        var live = Convert.FromHexString("0803000000010131AFF90000000000006F");
        var power = Convert.FromHexString("08040000000232000F08000000000000FE");
        var asleep = Convert.FromHexString("080300000001006506710000000000006D");
        var read = await new HidReplay(live, power).ReadAsync(receiver);
        Assert.Equal(50, Assert.Single(read.Cells).Percent);
        Assert.Equal(ChargeState.Unknown, read.Cells[0].Charge);
        Assert.Null(read.BindingToken);
        var x2 = HidReplay.At(0x3554, 0xf508, "X2 V2");
        var bus = new HidReplay(asleep, power);
        Assert.Equal(Failure.Disconnected, (await bus.ReadAsync(x2)).Error);
        Assert.Equal(StatusQuery.ReceiverLink, Assert.Single(bus.Queries));
        var awake = await new HidReplay(live, Convert.FromHexString("08040000000214000DF200000000000034")).ReadAsync(x2);
        Assert.Equal(20, Assert.Single(awake.Cells).Percent);
        Assert.Null(HidCatalog.Match(x2 with { Name = "X2" }));
        Assert.Equal("X2H Mini", HidCatalog.Match(x2 with { Name = "X2H Mini" })?.Model);
    }
}
