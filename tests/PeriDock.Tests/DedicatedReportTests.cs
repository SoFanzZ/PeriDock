using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class DedicatedReportTests
{
    [Theory]
    [InlineData(0x35bb, 0xa00b, 0xd0)]
    [InlineData(0x35bb, 0xa226, 0xd0)]
    [InlineData(0x3837, 0x4031, 0x4d)]
    public void SiblingsHaveToBeExcludedByAffirmativeReportIdEvidence(int vid, int pid, int id)
    {
        var device = HidReplay.At((ushort)vid, (ushort)pid);
        Assert.True(HidCatalog.NeedsReportMetadata((ushort)vid, (ushort)pid));
        Assert.False(HidCatalog.NeedsReportMetadata(0x373b, 0x1303));
        var port = device.Interfaces![0];
        var led = port with { HandleKey = "led", DedicatedReport = 0xed };
        var other = led with { HandleKey = "other", DedicatedReport = 0x71 };
        var endpoint = device with { Interfaces = [led, port, other] };
        var target = HidCatalog.Match(endpoint)!;
        Assert.Equal(port, target.Collection);
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal((byte)id, request.ExpectedReport);
        Assert.Equal(id, request.Payload[0]);
        Assert.Null(HidCatalog.Match(device with { Interfaces = [other, led] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [port with { DedicatedReport = null }] }));
        foreach (byte? value in new byte?[] { (byte)id, null })
        {
            var conflict = device with { Interfaces = [port, led with { DedicatedReport = value }] };
            Assert.Null(HidCatalog.Match(conflict, out var reason));
            Assert.Equal(UsbMatch.Ambiguous, reason);
        }
    }

    [Theory]
    [InlineData(0xa00b)]
    [InlineData(0xa226)]
    public async Task HecateRequiresOnlineRadioAndDoesNotUseLedWake(int pid)
    {
        var device = HidReplay.At(0x35bb, (ushort)pid);
        var reply = new byte[64];
        Convert.FromHexString("D035BB0A00013B01").CopyTo(reply, 0);
        var io = new HidReplay(reply);
        var level = Assert.Single((await io.ReadAsync(device)).Cells);
        Assert.Equal(59, level.Percent);
        Assert.Equal(ChargeState.Charging, level.Charge);
        Assert.Single(io.Queries);
        reply[5] = 0;
        Assert.Equal(Failure.Disconnected, (await new HidReplay(reply).ReadAsync(device)).Error);
        reply[5] = 1;
        reply[3] = 7;
        Assert.Empty((await new HidReplay(reply).ReadAsync(device)).Cells);
        var timeout = new HidReplay();
        Assert.Equal(Failure.Timeout, (await timeout.ReadAsync(device)).Error);
        Assert.Single(timeout.Queries);
    }

    private static byte[] Radio(int pid, int command, int value)
    {
        var frame = new byte[64];
        frame[0] = frame[1] = 2;
        frame[2] = 0x60;
        frame[6] = 5;
        frame[8] = pid == 0x0574 ? (byte)128 : (byte)0;
        frame[9] = pid == 0x056e ? (byte)0 : (byte)128;
        frame[10] = (byte)command;
        frame[11] = frame[12] = 1;
        frame[13] = (byte)value;
        for (int i = pid == 0x0565 ? 1 : 0; i < 62; i++) frame[62] ^= frame[i];
        return frame;
    }

    [Theory]
    [InlineData(0x0565)]
    [InlineData(0x056e)]
    [InlineData(0x056c)]
    [InlineData(0x057a)]
    [InlineData(0x0574)]
    [InlineData(0x101e)]
    public async Task RazerChecksAddressAndChargeIndependently(int pid)
    {
        var device = HidReplay.At(0x1532, (ushort)pid);
        var target = HidCatalog.Match(device)!;
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.False(request.IsReply(request.Payload));
        Assert.Equal(pid == 0x056e ? 0 : 128, request.Payload[9]);
        var battery = Radio(pid, 33, 50);
        var charging = Radio(pid, 42, 1);
        Assert.True(request.IsReply(battery));
        Assert.False(request.IsReply(charging));
        var io = new HidReplay(battery, charging);
        var cell = Assert.Single((await io.ReadAsync(device)).Cells);
        Assert.Equal(50, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal([StatusQuery.Battery, StatusQuery.Charging], io.Queries);
        var noCharge = new HidReplay(battery);
        Assert.Equal(ChargeState.Unknown, Assert.Single((await noCharge.ReadAsync(device)).Cells).Charge);
        var asleep = new HidReplay(Radio(pid, 33, 255));
        Assert.Equal(Failure.Disconnected, (await asleep.ReadAsync(device)).Error);
        Assert.Single(asleep.Queries);
        battery[62] ^= 0x40;
        Assert.Empty((await new HidReplay(battery).ReadAsync(device)).Cells);
        using var cancelled = new CancellationTokenSource();
        var stop = new HidReplay(Radio(pid, 33, 80)) { AfterResponse = cancelled.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stop.ReadAsync(device, cancelled.Token));
        Assert.Single(stop.Queries);
        Assert.False(stop.Claimed);
    }
}
