using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class RogAudioTests
{
    private static byte[] Frame(byte key, params byte[] data)
    {
        var frame = new byte[64];
        frame[0] = 0xcc;
        frame[1] = 0x12;
        frame[2] = key;
        data.CopyTo(frame, 5);
        return frame;
    }

    [Theory]
    [InlineData(0x1ad3, 7, 8)]
    [InlineData(0x1cac, 0x12, 0x11)]
    public async Task EarbudsAreACompleteSnapshotWithDistinctOffsetsAndChargeBits(int pid, byte level, byte charge)
    {
        var device = HidReplay.At(0x0b05, (ushort)pid);
        var target = HidCatalog.Match(device)!;
        Assert.True(device.PreviewProtocol && device.PollSensitive);
        Assert.True(target.Capabilities.HasFlag(Capability.MultipleCells));
        Assert.Equal(new StatusReportPair(0xcc, 0xcc), target.Reports);
        var power = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(Frame(level), power.Payload);
        Assert.Equal(Frame(charge), HidCatalog.Request(target, StatusQuery.Charging).Payload);
        Assert.False(power.IsReply(Frame(charge, 1)));
        Assert.False(power.IsReply(Frame(level).AsMemory(1)));
        Assert.False(power.IsReply(Frame(level == 7 ? (byte)0x12 : (byte)7)));
        byte[] data = level == 7 ? Frame(level, 5, 29, 73, 91) : Frame(level, 29, 73, 91);
        var io = new HidReplay(data, Frame(charge, 2));
        var result = await io.ReadAsync(device);
        Assert.True(result.IsSnapshot);
        Assert.Equal([29, 73, 91], result.Cells.Select(p => p.Percent!.Value));
        Assert.Equal([BatteryPosition.Left, BatteryPosition.Right, BatteryPosition.Case], result.Cells.Select(p => p.Position));
        Assert.Equal([ChargeState.NotCharging, ChargeState.Charging, ChargeState.Unknown], result.Cells.Select(p => p.Charge));
        Assert.True(result.HasValidCells(DateTimeOffset.UtcNow));
        Assert.Equal([StatusQuery.Battery, StatusQuery.Charging], io.Queries);
        Assert.False(io.Claimed);
    }

    [Theory]
    [InlineData(0, 65, 0, 2, BatteryPosition.Right, ChargeState.Charging)]
    [InlineData(19, 254, 255, 1, BatteryPosition.Left, ChargeState.Charging)]
    [InlineData(33, 255, 0, 4, BatteryPosition.Left, ChargeState.Unknown)]
    [InlineData(11, 0, 255, 255, BatteryPosition.Left, ChargeState.Unknown)]
    public async Task MissingEarOrBoxNeverBecomesAnEmptyBattery(byte left, byte right, byte box,
        byte flags, BatteryPosition side, ChargeState expected)
    {
        var io = new HidReplay(Frame(7, 1, left, right, box), Frame(8, flags));
        var result = await io.ReadAsync(HidReplay.At(0x0b05, 0x1ad3));
        var one = Assert.Single(result.Cells);
        Assert.True(result.IsSnapshot);
        Assert.Equal(side, one.Position);
        Assert.Equal(expected, one.Charge);
        Assert.True(one.Percent > 0);
    }

    [Theory]
    [InlineData(0x1afa)]
    [InlineData(0x1b84)]
    public async Task HeadsetRequiresLivePowerAndNeverInfersFullOrKeepsOldCharge(int pid)
    {
        var d = HidReplay.At(0x0b05, (ushort)pid);
        var data = Frame(7, 5, 100, 20);
        Assert.False(HidCatalog.Match(d)!.Capabilities.HasFlag(Capability.MultipleCells));
        var live = new HidReplay(data, Frame(8, 1));
        var cell = Assert.Single((await live.ReadAsync(d)).Cells);
        Assert.Equal(100, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal(ChargeState.Unknown, Assert.Single((await new HidReplay(data).ReadAsync(d)).Cells).Charge);
        Assert.Equal(ChargeState.Unknown, Assert.Single((await new HidReplay(data, data).ReadAsync(d)).Cells).Charge);
        Assert.Equal(LinkState.Offline, (await new HidReplay(data, Frame(8, 255, 170)).ReadAsync(d)).State);
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(Frame(7, 5, 101)).ReadAsync(d)).Error);
        Assert.Equal(Failure.Pending, (await new HidReplay(Frame(7, 5, 254)).ReadAsync(d)).Error);
    }

    [Fact]
    public async Task NoChargeQueryAfterEchoWrongKeyEmptyReplyCaseAloneDisconnectOrCancellation()
    {
        var d = HidReplay.At(0x0b05, 0x1cac);
        byte[] error = Frame(0xaa);
        error[1] = 0xff;
        foreach (byte[] bad in new[] { Frame(0x12), Frame(7, 55, 25, 66), Frame(0x12, 0, 0xff, 93),
            Frame(0x12, 0xff, 0xaa, 20), Frame(0x12)[..63], error })
        {
            var io = new HidReplay(bad);
            var result = await io.ReadAsync(d);
            Assert.Empty(result.Cells);
            Assert.Equal(StatusQuery.Battery, Assert.Single(io.Queries));
            Assert.False(io.Claimed);
        }
        using var cancel = new CancellationTokenSource();
        var interrupted = new HidReplay(Frame(0x12, 20, 30, 40)) { AfterResponse = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted.ReadAsync(d, cancel.Token));
        Assert.False(interrupted.Claimed);
        Assert.Single(interrupted.Queries);
    }
}
