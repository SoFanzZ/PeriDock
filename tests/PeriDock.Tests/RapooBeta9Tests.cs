using System.Buffers.Binary;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class RapooBeta9Tests
{
    [Theory]
    [InlineData(0x1413, 13, 0x20)]
    [InlineData(0x4613, 13, 0x12)]
    [InlineData(0x1417, 13, 0x20)]
    [InlineData(0x1423, 13, 0x20)]
    [InlineData(0x4616, 13, 0x12)]
    [InlineData(0x1414, 16, 0x20)]
    [InlineData(0x4614, 16, 0x12)]
    public async Task ShortFirmwareUsesDeclaredStatusSize(int pid, int length, int mode)
    {
        var device = HidReplay.At(0x24ae, (ushort)pid);
        var port = device.Interfaces![0] with { InputLength = length, OutputLength = length, Interface = 1 };
        device = HidCatalog.Classify(device with { Interfaces = [port] });
        Assert.True(device.AutoReadCandidate && device.ListenOnly);
        var target = HidCatalog.Match(device)!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Empty(request.Payload);
        Assert.Equal(HidExchange.Listen, request.Exchange);
        Assert.Equal(length, request.ReplyLength);
        var frame = new byte[length];
        frame[0] = 7;
        frame[1] = (byte)mode;
        frame[7] = (byte)(pid is 0x1413 or 0x4613 ? 0 : 1);
        frame[8] = 45;
        if (length == 16) BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(13), target.StatusProduct!.Value);
        Assert.Equal(45, Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells).Percent);
        if (length == 16) frame[13]++;
        else frame[1] = 0x33;
        Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
        Assert.Null(HidCatalog.Match(device with { Interfaces = [port with { OutputLength = 0 }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [port with { DedicatedReport = 0x09 }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [port, port with { HandleKey = "other" }] }));
    }

    [Theory]
    [InlineData(0x1417, ChargeState.Discharging)]
    [InlineData(0x1421, ChargeState.Discharging)]
    [InlineData(0x1464, ChargeState.Unknown)]
    public async Task FirmwareStatusZeroStillRequiresBodyAndRadio(int pid, ChargeState charge)
    {
        var device = HidReplay.At(0x24ae, (ushort)pid);
        var packet = new byte[19];
        packet[0] = 7;
        packet[1] = 0x20;
        packet[8] = 57;
        packet[18] = 0x80;
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(13), HidCatalog.Match(device)!.StatusProduct!.Value);
        var level = Assert.Single((await new HidReplay(packet).ReadAsync(device)).Cells);
        Assert.Equal(57, level.Percent);
        Assert.Equal(charge, level.Charge);
        foreach (int index in new[] { 8, 13, 18 })
        {
            var bad = packet.ToArray();
            bad[index] = 0;
            Assert.Empty((await new HidReplay(bad).ReadAsync(device)).Cells);
        }
    }

    [Fact]
    public async Task LegacyStatusIsPushOnlyOnCableAndRadio()
    {
        foreach (var profile in HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.RapooLegacy))
        {
            var device = HidReplay.At(profile.Vid, profile.Pid, "Rapoo Gaming Device");
            Assert.True(device.AutoReadCandidate && device.ListenOnly);
            var request = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
            Assert.Empty(request.Payload);
            Assert.Equal(HidExchange.Listen, request.Exchange);
            byte[] frame = [0xbb, 0xb0, 1, 0x40, 6, 1, 88];
            var level = Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells);
            Assert.Equal(88, level.Percent);
            Assert.Equal(Origin.PassiveHid, level.Source);
            frame[1] = 0xb1;
            Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
        }
    }
}
