using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class RadioIdentityTests
{
    [Theory]
    [InlineData(0x2401, 130, 5)]
    [InlineData(0x2502, 149, 10)]
    [InlineData(0x2502, 150, 10)]
    [InlineData(0x2502, 152, 10)]
    public async Task UnnumberedPadsRequireTheRadioAndTheRightScale(ushort pid, byte model, int maximum)
    {
        var device = HidReplay.At(0x37d7, pid);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(device));
        Assert.Equal(new StatusReportPair(0, 0), target.Reports);
        var primary = target.Collection;
        var other = target.Companion!;
        Assert.Null(HidCatalog.Match(device with { Interfaces = [primary, other with { Page = 0xffef }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [primary with { Interface = 3 }, other] }));
        if (pid == 0x2401)
        {
            var second = primary with { Interface = 2, HandleKey = "alternate" };
            Assert.NotNull(HidCatalog.Match(device with { Interfaces = [second, other] }));
            Assert.Null(HidCatalog.Match(device with { Interfaces = [primary, other, second] }));
        }
        var command = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(33, command.Payload.Length);
        Assert.Equal(Convert.FromHexString("005AA5010200"), command.Payload[..6]);
        Assert.All(command.Payload[6..], b => Assert.Equal(0, b));
        var sample = new byte[33];
        Convert.FromHexString("005AA5010100").CopyTo(sample, 0);
        sample[6] = model;
        sample[7] = 2;
        sample[12] = 5;
        Assert.True(command.IsReply(sample));
        var value = Assert.Single((await new HidReplay(sample).ReadAsync(device)).Cells);
        Assert.Equal(new BatterySteps(5, maximum), value.Steps);
        Assert.Null(value.Percent);
        sample[12] = 0x15;
        var charging = Assert.Single((await new HidReplay(sample).ReadAsync(device)).Cells);
        Assert.True(charging.ChargeOnly);
        Assert.Null(charging.Steps);
        sample[12] = (byte)(0x20 | maximum);
        Assert.Equal(ChargeState.Full, Assert.Single((await new HidReplay(sample).ReadAsync(device)).Cells).Charge);
        sample[12] = 0x21;
        Assert.Empty((await new HidReplay(sample).ReadAsync(device)).Cells);
        sample[12] = 1;
        sample[7] = 1;
        Assert.False(command.IsReply(sample));
        sample[7] = 2;
        sample[6] = 128;
        Assert.False(command.IsReply(sample));
    }

    [Theory]
    [InlineData("GS3104T-PRO 2.4G")]
    [InlineData("GS3075T 2.4G")]
    [InlineData("F108Pro Dongle")]
    public async Task SharedKeyboardIdDoesNotGrantQueriesToOtherViaInterfaces(string product)
    {
        var endpoint = HidReplay.At(0x05ac, 0x024f, product);
        var target = Assert.IsType<HidTarget>(HidCatalog.Match(endpoint));
        Assert.True(endpoint.PreviewProtocol && endpoint.PollSensitive);
        Assert.Equal(DeviceKind.Keyboard, target.Kind);
        Assert.Equal(Capability.Percent, target.Capabilities);
        Assert.Equal(3, target.Collection.Interface);
        Assert.Equal(new StatusReportPair(0, 0), target.Reports);
        Assert.Null(HidCatalog.Match(endpoint with { Name = "2.4G Wireless Receiver" }));
        var ports = endpoint.Interfaces!;
        Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [ports[0] with { Interface = 4 }, .. ports.Skip(1)] }));
        Assert.Null(HidCatalog.Match(endpoint with { Interfaces = [ports[0] with { InputLength = 65 }, .. ports.Skip(1)] }));
        var query = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Null(query.FollowUp);
        Assert.Equal(33, query.Payload.Length);
        Assert.Equal((byte)0x21, query.Payload[^1]);
        Assert.False(query.IsReply(query.Payload));
        var answer = query.Payload.ToArray();
        answer[4] = 97;
        answer[^1] = 0x82;
        var cell = Assert.Single((await new HidReplay(answer).ReadAsync(endpoint)).Cells);
        Assert.Equal(97, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        answer[^1]++;
        Assert.Empty((await new HidReplay(answer).ReadAsync(endpoint)).Cells);
        Assert.Empty((await new HidReplay(query.Payload).ReadAsync(endpoint)).Cells);
    }
}
