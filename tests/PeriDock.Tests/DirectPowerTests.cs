using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DirectPowerTests
{
    [Fact]
    public async Task EveryDirectProfileNeedsTheMatchingReportAndRejectsEmptySleepAndInvalidLevels()
    {
        foreach (var p in HidCatalog.Profiles.Where(p => p.Protocol == HidProtocol.RogDirect))
        {
            var endpoint = HidCatalog.Classify(CatalogTests.Fixture(p));
            var target = HidCatalog.Match(endpoint)!;
            var port = target.Collection;
            Assert.True(endpoint.PreviewProtocol);
            if (p.Kind == DeviceKind.Keyboard && p.Link == LinkKind.Receiver) Assert.True(endpoint.PollSensitive);
            Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [port with { DedicatedReport = 1 }] }));
            Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [port with { DedicatedReport = null }] }));
            Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [port with { InputLength = 66 }] }));
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            Assert.Equal((byte)0, request.ExpectedReport);
            Assert.Equal(0, request.Payload[0]);
            Assert.Equal(0x12, request.Payload[1]);
            Assert.Equal(p.Kind == DeviceKind.Mouse ? 7 : 1, request.Payload[2]);
            Assert.False(request.Payload.AsSpan(3).ContainsAnyExcept((byte)0));
            var echo = request.Payload.ToArray();
            Assert.Empty((await new HidReplay(echo).ReadAsync(endpoint)).Cells);
            echo[1] = 0xff;
            echo[2] = 0xaa;
            Assert.Empty((await new HidReplay(echo).ReadAsync(endpoint)).Cells);
            var data = request.Payload.ToArray();
            data[5] = data[6] = data[7] = data[11] = 235;
            Assert.Equal(Failure.InvalidReport, (await new HidReplay(data).ReadAsync(endpoint)).Error);
            data[0] = 2;
            Assert.False(request.IsReply(data));
        }
    }

    [Theory]
    [InlineData(0x1a85, 43)]
    [InlineData(0x193c, 88)]
    [InlineData(0x1b04, 88)]
    [InlineData(0x1b63, 51)]
    [InlineData(0x19f4, 51)]
    public async Task ReadsTheFieldDefinedForThisModel(int pid, int expected)
    {
        var device = HidReplay.At(0x0b05, (ushort)pid);
        var target = HidCatalog.Match(device)!;
        var frame = HidCatalog.Request(target, StatusQuery.Battery).Payload;
        frame[5] = 51;
        frame[6] = 43;
        frame[9] = 1;
        frame[10] = 0;
        frame[11] = 88;
        var io = new HidReplay(frame);
        var sample = Assert.Single((await io.ReadAsync(device)).Cells);
        Assert.Equal(expected, sample.Percent);
        Assert.Null(sample.Tier);
        Assert.Equal(pid == 0x19f4 ? ChargeState.Unknown : device.Kind == DeviceKind.Keyboard
            ? ChargeState.Charging : ChargeState.NotCharging, sample.Charge);
        Assert.Equal(StatusQuery.Battery, Assert.Single(io.Queries));
    }

    [Theory]
    [InlineData(1, BatteryTier.Low)]
    [InlineData(2, BatteryTier.Medium)]
    [InlineData(3, BatteryTier.High)]
    [InlineData(4, BatteryTier.Full)]
    public async Task QuarterGaugesStayQualitativeAndDoNotEmitPercentages(byte raw, BatteryTier expected)
    {
        var device = HidReplay.At(0x0b05, 0x1949);
        var frame = new byte[65];
        frame[1] = 0x12;
        frame[2] = 7;
        frame[5] = raw;
        var sample = Assert.Single((await new HidReplay(frame).ReadAsync(device)).Cells);
        Assert.Equal(expected, sample.Tier);
        Assert.Null(sample.Percent);
        Assert.NotEqual(ChargeState.Full, sample.Charge);
        frame[5] = 5;
        Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
    }

    [Theory]
    [InlineData(0x1a20, ChargeState.Unknown)]
    [InlineData(0x1a21, ChargeState.Unknown)]
    [InlineData(0x1a22, ChargeState.Unknown)]
    [InlineData(0x1a23, ChargeState.Charging)]
    [InlineData(0x1026, ChargeState.Charging)]
    public async Task VgnOnlyAsksForB306AndNeverProbesKeychronSlots(int pid, ChargeState state)
    {
        var device = HidReplay.At(0x391d, (ushort)pid);
        var target = HidCatalog.Match(device)!;
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Null(request.FollowUp);
        Assert.Equal(new StatusReportPair(0xb3, 0xb4), target.Reports);
        Assert.Equal(0xb3, request.Payload[0]);
        Assert.Equal(6, request.Payload[1]);
        var frame = new byte[64];
        Convert.FromHexString("B40600202060900120034006800C001901060005A450C3").CopyTo(frame, 0);
        var io = new HidReplay(frame);
        var reading = Assert.Single((await io.ReadAsync(device)).Cells);
        Assert.Equal(36, reading.Percent);
        Assert.Equal(state, reading.Charge);
        Assert.Equal(StatusQuery.Battery, Assert.Single(io.Queries));
        frame[20] = 128;
        Assert.Empty((await new HidReplay(frame).ReadAsync(device)).Cells);
        frame[0] = 0xb6;
        Assert.False(request.IsReply(frame));
    }

    [Fact]
    public async Task NanoReceiverUsesTheSoleDocumentedBatteryRequestAndIgnoresOtherEvents()
    {
        var radio = HidReplay.At(0x373b, 0x11fe);
        var target = HidCatalog.Match(radio)!;
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        var io = new HidReplay(Convert.FromHexString("08040000000232010F960000000000006F"));
        var cell = Assert.Single((await io.ReadAsync(radio)).Cells);
        Assert.Equal(50, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal(StatusQuery.Battery, Assert.Single(io.Queries));
        var notification = new byte[17];
        notification[0] = 8;
        notification[1] = 0x0a;
        notification[6] = 0x40;
        Assert.False(HidCatalog.Request(target, StatusQuery.Battery).IsReply(notification));
        Assert.Empty((await new HidReplay(notification).ReadAsync(radio)).Cells);
    }

    [Fact]
    public async Task AtkNearlinkCableOnlyUsesThe17ByteCollectionAndNeverFallsBackToTheSibling()
    {
        var device = HidReplay.At(0x373b, 0x10c7);
        var port = device.Interfaces![0];
        var sibling = port with { HandleKey = "wide", InputLength = 20, OutputLength = 20 };
        device = device with { Interfaces = [sibling, .. device.Interfaces] };
        Assert.Equal(port, HidCatalog.Match(device)!.Collection);
        var io = new HidReplay(Convert.FromHexString("08040000000250010F8200000000000065"));
        var cell = Assert.Single((await io.ReadAsync(device)).Cells);
        Assert.Equal(80, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal(StatusQuery.Battery, Assert.Single(io.Queries));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [sibling, device.Interfaces[2]] }));
    }
}
