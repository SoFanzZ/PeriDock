using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class ModernKeyboardTests
{
    [Theory]
    [InlineData(0x3033, "MCHOSE G75 V2 2.4G")]
    [InlineData(0x3033, "MCHOSE K99 V3 2.4G")]
    [InlineData(0x3033, "MCHOSE G87 V2 2.4G")]
    [InlineData(0x2015, "MCHOSE G87 V2")]
    public async Task GlwRequiresNamedModelExactLengthAndConfigChecksum(int pid, string name)
    {
        var endpoint = HidReplay.At(0x3837, (ushort)pid, name);
        var target = HidCatalog.Match(endpoint)!;
        Assert.Null(HidCatalog.Match(endpoint with { Name = "MCHOSE K87S 2.4G" }));
        Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [target.Collection with { Usage = 6 }] }));
        if (pid == 0x3033)
        {
            Assert.Equal(0xff31, target.Collection.Page);
            Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [target.Collection] }));
        }
        else Assert.Equal(LinkKind.Cable, endpoint.Link);

        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal("005505003838000000", Convert.ToHexString(query.Payload.AsSpan(0, 9)));
        Assert.False(query.IsReply(query.Payload));
        var bytes = query.Payload.ToArray();
        bytes[1] = 0xaa;
        bytes[41] = 0x80 | 59;
        bytes[4] = 56 + 128 + 59;
        Assert.True(query.IsReply(bytes));
        var reading = Assert.Single((await new HidReplay(bytes).ReadAsync(endpoint)).Cells);
        Assert.Equal(59, reading.Percent);
        Assert.Equal(ChargeState.Charging, reading.Charge);
        bytes[^1]++;
        Assert.Empty((await new HidReplay(bytes).ReadAsync(endpoint)).Cells);
        bytes[5]--;
        Assert.False(query.IsReply(bytes));
        bytes[5]++;
        bytes[6] = 1;
        Assert.False(query.IsReply(bytes));
    }

    private static byte[] Info(int product, int length, int link, int level = 40, int charge = 1)
    {
        var data = new byte[64];
        data[0] = 77;
        data[1] = data[2] = 1;
        data[3] = (byte)length;
        data[5] = 9;
        data[8] = 0x37;
        data[9] = 0x38;
        data[10] = (byte)product;
        data[11] = (byte)(product >> 8);
        data[18] = (byte)link;
        data[19] = (byte)charge;
        data[20] = (byte)level;
        for (int i = 2; i < 8 + length; i++) data[8 + length] ^= data[i];
        return data;
    }

    [Theory]
    [InlineData(0x1015, "MCHOSE K87 V3 2.4G", 0x2023, 20)]
    [InlineData(0x1015, "MCHOSE G98 V3 2.4G", 0x2025, 20)]
    [InlineData(0x1018, "MCHOSE A7 V3 Ultra+", 0x4026, 14)]
    public async Task InfoNeedsMatchingVendorModelLinkAndIntegrity(int pid, string product, int model, int length)
    {
        var device = HidReplay.At(0x3837, (ushort)pid, product);
        var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
        Assert.Equal((byte)0x4d, request.ExpectedReport);
        Assert.Equal("4D0101000009000008", Convert.ToHexString(request.Payload.AsSpan(0, 9)));
        Assert.False(request.IsReply(request.Payload));
        var frame = Info(model, length, 2);
        Assert.True(request.IsReply(frame));
        var reading = Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells);
        Assert.Equal(40, reading.Percent);
        Assert.Equal(ChargeState.Charging, reading.Charge);
        var zero = Assert.Single((await new HidReplay(Info(model, length, 2, 0, 4)).ReadAsync(device)).Cells);
        Assert.Equal(0, zero.Percent);
        Assert.Equal(ChargeState.Unknown, zero.Charge);
        Assert.Equal(Failure.Disconnected, (await new HidReplay(Info(model, length, 0)).ReadAsync(device)).Error);
        foreach (var bad in new[] { Info(model, length, 1), Info(model, length - 1, 2),
                     Info(model, length, 2, 101), Info(model == 0x2023 ? 0x2025 : 0x2023, length, 2) })
            Assert.Empty((await new HidReplay(bad).ReadAsync(device)).Cells);
        frame[8 + length]++;
        Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
        frame[3] = 255;
        Assert.False(request.IsReply(frame));
        frame[3] = 1;
        frame[8] = 255;
        Assert.Equal(Failure.Disconnected, (await new HidReplay(frame).ReadAsync(device)).Error);
    }

    [Fact]
    public async Task SemicoNeverSendsToGenericMiceOrCountsOfflineCache()
    {
        var keyboard = HidReplay.At(0x1a2c, 0x8fff);
        Assert.Null(HidCatalog.Match(keyboard with { Name = "2.4 Wireless Device" }));
        Assert.Null(HidCatalog.Match(keyboard with { Name = "Delux M400" }));
        var request = HidCatalog.Request(HidCatalog.Match(keyboard)!, StatusQuery.Battery);
        Assert.False(request.IsReply(request.Payload));
        var frame = request.Payload.ToArray();
        frame[6] = 30;
        Assert.Equal(Failure.Disconnected, (await new HidReplay(frame).ReadAsync(keyboard)).Error);
        frame[7] = 1;
        var cell = Assert.Single((await new HidReplay(frame).ReadAsync(keyboard)).Cells);
        Assert.Equal(30, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        frame[7] = 4;
        Assert.Empty((await new HidReplay(frame).ReadAsync(keyboard)).Cells);
        frame[5]++;
        Assert.False(request.IsReply(frame));
    }

    [Theory]
    [InlineData(0xfef9, "NUT75 2.4G", 65)]
    [InlineData(0xfefc, "AJAZZ AK820MAX", 33)]
    public async Task SeparateSonixPacketSizesAreNotFallbacks(int pid, string name, int size)
    {
        var device = HidReplay.At(0x0c45, (ushort)pid, name);
        var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
        Assert.Equal(size, request.Payload.Length);
        var reply = request.Payload.ToArray();
        reply[1] = 0x55;
        reply[25] = 2;
        reply[26] = 83;
        Assert.True(request.IsReply(reply));
        var cell = Assert.Single((await new HidReplay(reply).ReadAsync(device)).Cells);
        Assert.Equal(83, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        Array.Resize(ref reply, size == 65 ? 33 : 65);
        Assert.False(request.IsReply(reply));
        Assert.Empty((await new HidReplay(reply).ReadAsync(device)).Cells);
    }
}
