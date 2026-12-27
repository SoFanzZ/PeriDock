using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class KeyboardProtocolTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    private static byte[] Packet(params byte[] head)
    {
        byte[] bytes = new byte[20];
        head.CopyTo(bytes, 0);
        bytes[19] = unchecked((byte)head.Sum(x => x));
        return bytes;
    }

    private static byte[] Model(int id) =>
        Packet(0x13, 5, 1, 0, 10, 3, 0, 0, 0, (byte)(id >> 8), (byte)id, 1);

    [Theory]
    [InlineData(0x0212, true)]
    [InlineData(0x0158, true)]
    [InlineData(0x00a4, true)]
    [InlineData(0x01df, false)]
    [InlineData(0x021c, false)]
    [InlineData(0x0115, false)]
    public void OnlyFreshValidIdentitySelectsAPushOrBatteryQuery(int id, bool push)
    {
        var init = ByKeyboard.Request(HidProtocol.ByShared);
        Assert.False(init.IsReply(init.Payload));
        Assert.Equal(Packet(0x13, 5, 1), init.Payload);
        var ack = Model(id);
        Assert.True(init.IsReply(ack));
        var next = init.FollowUp!(ack);
        Assert.Null(next.FollowUp);
        Assert.Equal(push ? HidExchange.Listen : HidExchange.Output, next.Exchange);
        Assert.Equal(push ? Array.Empty<byte>() : Packet(0x13, 0x4a, 1), next.Payload);
        var poll = Packet(0x13, 0x4a, 1, 0, 2, 84, 1);
        var status = Packet(0x13, 10, 1, 0, 4, 2, 1, 0);
        var change = Packet(0x13, 10, 1, 0, 4, 5, 54, 0x10);
        Assert.False(next.IsReply(status));
        Assert.Equal(push, next.IsReply(change));
        Assert.Equal(!push, next.IsReply(poll));
        var message = push ? change : poll;
        var cell = Assert.Single(ByKeyboard.Decode(HidProtocol.ByShared, message, Now).Cells);
        Assert.Equal(push ? 54 : 84, cell.Percent);
        Assert.Equal(push ? ChargeState.Charging : ChargeState.NotCharging, cell.Charge);
        Assert.Null(cell.SampledAt);
        Assert.Empty(ByKeyboard.Decode(HidProtocol.ByShared, status, Now).Cells);
        for (var i = 0; i < 20; i++)
        {
            var invalid = ack.ToArray();
            invalid[i] ^= 1;
            Assert.Throws<DeviceException>(() => init.FollowUp!(invalid));
            invalid = message.ToArray();
            invalid[i] ^= 1;
            Assert.Empty(ByKeyboard.Decode(HidProtocol.ByShared, invalid, Now).Cells);
        }
    }

    [Fact]
    public void UnrecognizedAndTruncatedFramesNeverPromptAnotherWrite()
    {
        var request = ByKeyboard.Request(HidProtocol.ByShared);
        var ack = Model(0x01df);
        for (int i = 0; i < 20; i++)
        {
            var prefix = ack[..i];
            Assert.False(request.IsReply(prefix));
            Assert.Throws<DeviceException>(() => request.FollowUp!(prefix));
        }
        foreach (var value in new[] { 0, 0xff, 0x01de, 0xffff })
            Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(() => request.FollowUp!(Model(value))).Reason);
        Assert.Empty(ByKeyboard.Decode(HidProtocol.ByShared, Packet(0x13, 0x4a, 1, 0, 2, 1, 0), Now).Cells);
        Assert.Empty(ByKeyboard.Decode(HidProtocol.ByKeyboard, Packet(0x13, 0x4a, 1, 0, 2, 105, 0), Now).Cells);
        Assert.Empty(ByKeyboard.Decode(HidProtocol.ByKeyboard, Packet(0x13, 10, 1, 0, 4, 5, 54, 0), Now).Cells);
    }

    [Fact]
    public async Task VgnAndMchoseDoNotBorrowEachOthersTransferMethod()
    {
        var sample = Packet(0x13, 0x4a, 1, 0, 2, 22, 0x20);
        foreach (var profile in HidCatalog.Profiles.Where(p => p.Protocol is HidProtocol.ByKeyboard or HidProtocol.ByControl))
        {
            var device = HidCatalog.Classify(CatalogTests.Fixture(profile));
            var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
            Assert.Equal(profile.Vid == 0x41e4 ? HidExchange.SetOutput : HidExchange.Output, request.Exchange);
            Assert.Null(request.FollowUp);
            var report = await new HidReplay(sample).ReadAsync(device);
            Assert.Equal(22, Assert.Single(report.Cells).Percent);
            Assert.Equal(ChargeState.Unknown, report.Cells[0].Charge);
        }
    }

    [Fact]
    public async Task AulaPageAcceptsOnlyWirelessModeAndLeavesUnverifiedChargeUnknown()
    {
        var device = HidReplay.At(0x0c45, 0xfefc, "AULA F87ProV2C Dongle");
        var target = HidCatalog.Match(device)!;
        Assert.Equal(Capability.Percent, target.Capabilities);
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        var frame = new byte[33];
        frame[1] = 0x55;
        frame[2] = 0x10;
        frame[3] = 24;
        frame[25] = 2;
        frame[26] = 47;
        frame[27] = 1;
        Assert.True(query.IsReply(frame));
        var cell = Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells);
        Assert.Equal(47, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        frame[25] = 0;
        Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
        frame[25] = 2;
        frame[26] = 0;
        Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
    }
}
