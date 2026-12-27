using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class Apex5Tests
{
    private static byte[] Data(byte level)
    {
        // Synthetic heartbeat. Byte 25 is deliberately constant at 0x28.
        var sample = new byte[32];
        Convert.FromHexString("045AA5010100800200000000").CopyTo(sample, 0);
        sample[12] = level;
        sample[25] = 40;
        return sample;
    }

    [Theory]
    [InlineData(0, BatteryTier.Empty)]
    [InlineData(1, BatteryTier.Low)]
    [InlineData(2, BatteryTier.Medium)]
    [InlineData(3, BatteryTier.Medium)]
    [InlineData(4, BatteryTier.High)]
    [InlineData(5, BatteryTier.Full)]
    public async Task KeepsTheReportedScaleAndNeverGuessesPercentage(byte code, BatteryTier tier)
    {
        var pad = HidReplay.At(0x37d7, 0x2501);
        Assert.Equal(DeviceKind.Gamepad, pad.Kind);
        Assert.True(pad.PollSensitive && pad.PreviewProtocol);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(pad));
        Assert.Equal(Capability.Tier | Capability.Charging, target.Capabilities);
        Assert.Equal(new StatusReportPair(3, 4), target.Reports);
        Assert.Equal(0xffa0, target.PortFor(StatusQuery.Battery).Page);
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Output, query.Exchange);
        Assert.Equal(32, query.Payload.Length);
        Assert.Equal(Convert.FromHexString("035AA5010203"), query.Payload[..6]);
        Assert.All(query.Payload[6..], b => Assert.Equal(0, b));
        Assert.False(query.IsReply(query.Payload));
        var raw = Data(code);
        Assert.True(query.IsReply(raw));
        var cell = Assert.Single((await new HidReplay(raw).ReadAsync(pad)).Cells);
        Assert.True(cell.IsValid);
        Assert.Null(cell.Percent);
        Assert.Equal(tier, cell.Tier);
        Assert.Equal(new BatterySteps(code, 5), cell.Steps);
        Assert.Equal(ChargeState.NotCharging, cell.Charge);
        Assert.False((cell with { Steps = new(6, 5) }).IsValid);
        Assert.False((cell with { Percent = 40 }).IsValid);
    }

    [Fact]
    public async Task ChargingCodeReplacesTheGaugeAndForeignCommandsAreIgnored()
    {
        var pad = HidReplay.At(0x37d7, 0x2501);
        var cell = Assert.Single((await new HidReplay(Data(0x11)).ReadAsync(pad)).Cells);
        Assert.True(cell.ChargeOnly && cell.IsValid);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Null(cell.Percent);
        Assert.Null(cell.Tier);
        Assert.Null(cell.Steps);
        Assert.False((cell with { ChargeOnly = false }).IsValid);
        Assert.False((cell with { Charge = ChargeState.Full }).IsValid);
        Assert.False((cell with { SampledAt = null }).IsValid);
        Assert.False((cell with { Source = Origin.Windows }).IsValid);
        Assert.False((cell with { Tier = BatteryTier.Low }).IsValid);
        foreach (var (at, change) in new[] { (0, 3), (3, 0x52), (4, 2), (7, 0), (12, 6), (12, 40), (12, 255) })
        {
            var raw = Data(2);
            raw[at] = (byte)change;
            Assert.Equal(Failure.InvalidReport, (await new HidReplay(raw).ReadAsync(pad)).Error);
        }
        Assert.False(Flydigi.Request(0x2501).IsReply(Data(2).AsMemory(0, 31)));
        Assert.Equal(Failure.Unsupported, Assert.Throws<DeviceException>(() =>
            HidCatalog.Request(HidCatalog.Match(pad)!, StatusQuery.Charging)).Reason);
    }
}
