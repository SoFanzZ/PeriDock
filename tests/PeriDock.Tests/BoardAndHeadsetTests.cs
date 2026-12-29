using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class BoardAndHeadsetTests
{
    [Fact]
    public void SharedKeyboardIdCannotSelectAGenericQuery()
    {
        var vgn = HidReplay.At(0x320f, 0x5088, "VGN V98 PRO 2.4G Dongle");
        var atk = HidReplay.At(0x320f, 0x5088, "ATK V75X 2.4G Dongle");
        var a = HidCatalog.Request(HidCatalog.Match(vgn)!, StatusQuery.Battery);
        var b = HidCatalog.Request(HidCatalog.Match(atk)!, StatusQuery.Battery);
        Assert.Equal(new byte[] { 4, 0, 0, 0x1a, 6 }, a.Payload[..5]);
        Assert.True(b.Payload[1] != 0 || b.Payload[2] != 0);
        var frame = b.Payload.ToArray();
        frame[8] = 60;
        Assert.True(b.IsReply(frame));
        Assert.False(a.IsReply(frame));
        Assert.False(HidCatalog.Request(HidCatalog.Match(atk)!, StatusQuery.Battery).IsReply(frame));
        Assert.False(a.IsReply(a.Payload));
        Assert.False(b.IsReply(b.Payload));
        frame[3] = 0x1b;
        Assert.False(b.IsReply(frame));
        foreach (var name in new[] { "Wireless Gaming Keyboard", "Rainy 75", "VGN S99 Pro", "ATK Z87 Dongle" })
            Assert.Null(HidCatalog.Match(vgn with { Name = name }));
    }

    [Theory]
    [InlineData("VGN V98 PRO 2.4G Dongle", 91, 0, ChargeState.NotCharging)]
    [InlineData("VGN S99 2.4G Dongle", 41, 1, ChargeState.Charging)]
    [InlineData("ATK V75X 2.4G Dongle", 100, 2, ChargeState.Full)]
    [InlineData("ATK V75X 2.4G Dongle", 68, 2, ChargeState.Unknown)]
    public async Task OnlyWellFormedBoardRepliesProduceReadings(string name, int value, int state, ChargeState charge)
    {
        var device = HidReplay.At(0x320f, 0x5088, name);
        var response = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery).Payload;
        response[8] = (byte)value;
        response[9] = (byte)state;
        var reading = Assert.Single((await new HidReplay(response).ReadAsync(device)).Cells);
        Assert.Equal(value, reading.Percent);
        Assert.Equal(charge, reading.Charge);
        foreach (var rejected in new[] { (0, 0), (110, 0), (17, 4) })
        {
            response[8] = (byte)rejected.Item1;
            response[9] = (byte)rejected.Item2;
            Assert.Empty((await new HidReplay(response).ReadAsync(device)).Cells);
        }
        response[3] = 0xff;
        var sleeping = await new HidReplay(response).ReadAsync(device);
        Assert.Equal(LinkState.Offline, sleeping.State);
        Assert.NotEqual(ReadStage.DeviceRejected, sleeping.Stage);
    }

    [Fact]
    public async Task AnExplicitCableRejectionIsNeitherAnEchoNorASleepingKeyboard()
    {
        var device = HidReplay.At(0x320f, 0x5055, "ATK V75X");
        var response = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery).Payload;
        response[3] = 0xff;
        var rejected = await new HidReplay(response).ReadAsync(device);
        Assert.Equal(Failure.Unsupported, rejected.Error);
        Assert.Equal(ReadStage.DeviceRejected, rejected.Stage);
        Assert.NotEqual(LinkState.Offline, rejected.State);
        Assert.Empty(rejected.Cells);
    }

    [Fact]
    public async Task CherryPowerConnectedDoesNotAssertCharging()
    {
        var d = HidReplay.At(0x046a, 0x01e4);
        var q = HidCatalog.Request(HidCatalog.Match(d)!, StatusQuery.Battery);
        Assert.Equal(new byte[] { 4, 0x72, 0, 0x1a, 3, 0, 0, 0x55 }, q.Payload[..8]);
        var frame = q.Payload.ToArray();
        frame[1] = 0x97;
        frame[7] = 0;
        frame[8] = 46;
        frame[9] = 1;
        Assert.True(q.IsReply(frame));
        var reading = Assert.Single((await new HidReplay(frame).ReadAsync(d)).Cells);
        Assert.Equal(PowerSource.External, reading.Power);
        Assert.Equal(ChargeState.Unknown, reading.Charge);
        var mx2 = BoardStatus.Request(HidProtocol.CherryBoard2);
        Assert.Equal(new byte[] { 4, 0x20, 0, 0x1a, 6 }, mx2.Payload[..5]);
        Assert.False(mx2.IsReply(frame));
    }

    [Fact]
    public async Task N9AcceptsOnlyTheHeadsetStatusAndPreservesReportedValue()
    {
        var d = HidReplay.At(0x373b, 0x1262);
        var target = HidCatalog.Match(d)!;
        Assert.Equal(0xff90, target.Collection.Page);
        var q = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(new byte[] { 0x55, 0x65, 1 }, q.Payload[..3]);
        Assert.False(q.IsReply(q.Payload));
        var frame = q.Payload.ToArray();
        frame[2] = 97;
        frame[3] = 4;
        var cell = Assert.Single((await new HidReplay(frame).ReadAsync(d)).Cells);
        Assert.Equal(97, cell.Percent);
        Assert.Equal(ChargeState.Full, cell.Charge);
        frame[3] = 0;
        Assert.Empty((await new HidReplay(frame).ReadAsync(d)).Cells);
        frame[1] = 0xaa;
        Assert.False(q.IsReply(frame));
        Assert.Empty((await new HidReplay(frame).ReadAsync(d)).Cells);
    }

    [Theory]
    [InlineData(0x12e0)]
    [InlineData(0x12e5)]
    public async Task NovaIgnoresStationTrafficAndOfflineCachedLevels(int pid)
    {
        var d = HidReplay.At(0x1038, (ushort)pid);
        var q = HidCatalog.Request(HidCatalog.Match(d)!, StatusQuery.Battery);
        var frame = q.Payload.ToArray();
        frame[6] = 4;
        frame[15] = 2;
        Assert.True(q.IsReply(frame));
        var cell = Assert.Single((await new HidReplay(frame).ReadAsync(d)).Cells);
        Assert.Null(cell.Percent);
        Assert.Equal(BatteryTier.Medium, cell.Tier);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        frame[15] = 1;
        Assert.Equal(LinkState.Offline, (await new HidReplay(frame).ReadAsync(d)).State);
        frame[15] = 8;
        frame[6] = 9;
        Assert.Empty((await new HidReplay(frame).ReadAsync(d)).Cells);
        frame[1] = 0xb1;
        Assert.False(q.IsReply(frame));
        Assert.Empty((await new HidReplay(frame).ReadAsync(d)).Cells);
    }
}
