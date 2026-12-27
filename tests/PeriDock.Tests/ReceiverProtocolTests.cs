using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ReceiverProtocolTests
{
    [Theory]
    [InlineData(0x2028, LinkKind.Cable)]
    [InlineData(0x202e, LinkKind.Receiver)]
    public async Task Retro87RequiresTheKeyboardFunctionAndRejectsAController(ushort pid, LinkKind link)
    {
        var keyboard = HidReplay.At(0x2dc8, pid);
        var ports = keyboard.Interfaces!;
        Assert.Equal(link, keyboard.Link);
        Assert.True(keyboard.PreviewProtocol);
        var extra = ports[1] with { HandleKey = "extra", InputLength = 17, OutputLength = 0 };
        var composite = keyboard with { Interfaces = [.. ports, extra] };
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(composite));
        Assert.Equal(0xffa0, target.PortFor(StatusQuery.Battery).Page);
        foreach (ushort usage in new ushort[] { 4, 5 })
            Assert.Null(HidCatalog.Match(keyboard with { Interfaces = [.. ports, extra with { Usage = usage }] }));
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(link == LinkKind.Receiver, query.FollowUp != null);
        byte[] level = [2, 4, 3, 10, 6, 0, 0, 0, 0, 0, 96, .. new byte[53]];
        var sample = Assert.Single((await new HidReplay(level).ReadAsync(keyboard)).Cells);
        Assert.Equal(96, sample.Percent);
        Assert.Equal(ChargeState.Unknown, sample.Charge);
        level[10] = 101;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(level).ReadAsync(keyboard)).Error);
    }

    [Theory]
    [InlineData(0x103e, "GameSir Tarantula Pro", 13)]
    [InlineData(0x103e, "GameSir NovaPro", 13)]
    [InlineData(0x1098, "XBOX 360 For Windows", 19)]
    public async Task GameSirDoesNotConfuseChargingSentinelsWithBattery(ushort pid, string product, int offset)
    {
        var ep = HidReplay.At(0x3537, pid, product);
        Assert.True(ep.PreviewProtocol && ep.PollSensitive);
        var request = HidCatalog.Request(HidCatalog.Match(ep)!, StatusQuery.Battery);
        var frame = new byte[request.ReplyLength];
        Assert.False(request.IsReply(request.Payload));
        Assert.False(request.IsReply(frame));
        byte[] header = offset == 13 ? [6, 14, 10, 1] : [0, 1];
        header.CopyTo(frame, 0);
        frame[offset] = 72;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(frame).ReadAsync(ep)).Error);
        frame[offset == 13 ? 8 : 4] = 33;
        Assert.True(request.IsReply(frame));
        Assert.Equal(72, Assert.Single((await new HidReplay(frame).ReadAsync(ep)).Cells).Percent);
        frame[offset] = 255;
        var charge = Assert.Single((await new HidReplay(frame).ReadAsync(ep)).Cells);
        Assert.True(charge.IsValid && charge.ChargeOnly);
        Assert.Null(charge.Percent);
        frame[offset] = 0;
        Assert.Equal(Failure.Pending, (await new HidReplay(frame).ReadAsync(ep)).Error);
        frame[offset] = 212;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(frame).ReadAsync(ep)).Error);
        frame[1] = offset == 13 ? (byte)13 : (byte)0xf4;
        Assert.False(request.IsReply(frame));
    }

    [Fact]
    public async Task Ak820MaxPlusRequiresTheSpecificReleaseAndInternalProduct()
    {
        var ep = HidReplay.At(0x0c45, 0xfefe, "AJAZZ AK820MAX");
        Assert.Null(HidCatalog.Match(ep with { Interfaces = ep.Interfaces!.Select(i => i with { Revision = 0x139 }).ToArray() }));
        var data = new byte[33];
        data[1] = 0x55;
        data[2] = 0x10;
        data[3] = 0x18;
        data[13] = 0x45;
        data[14] = 0x0c;
        data[15] = 0x44;
        data[16] = 0x80;
        data[25] = 2;
        data[26] = 99;
        Assert.Equal(99, Assert.Single((await new HidReplay(data).ReadAsync(ep)).Cells).Percent);
        data[15]++;
        Assert.Equal(Failure.Unsupported, (await new HidReplay(data).ReadAsync(ep)).Error);
    }
}
