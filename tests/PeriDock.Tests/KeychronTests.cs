using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

public sealed class KeychronTests
{
    [Theory]
    [InlineData(0xd048, 0xe4, 100, ChargeState.Charging)]
    [InlineData(0xd09d, 0x02, 2, ChargeState.Discharging)]
    public async Task CableRequestsOnlyBaseInfo(int pid, int power, int level, ChargeState state)
    {
        var device = HidReplay.At(0x3434, (ushort)pid);
        var read = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
        Assert.Null(read.FollowUp);
        Assert.Equal(0xb3, read.Payload[0]);
        var reply = new byte[64];
        reply[0] = 0xb4;
        reply[1] = 6;
        reply[20] = (byte)power;
        var result = await new HidReplay(reply).ReadAsync(device);
        var cell = Assert.Single(result.Cells);
        Assert.Equal(level, cell.Percent);
        Assert.Equal(state, cell.Charge);
        foreach (byte bad in new byte[] { 0, 128, 101, 255 })
        {
            reply[20] = bad;
            Assert.Empty((await new HidReplay(reply).ReadAsync(device)).Cells);
        }
        reply[20] = 85;
        reply[0] = 0xb6;
        Assert.Empty((await new HidReplay(reply).ReadAsync(device)).Cells);
    }

    [Fact]
    public void SharedReceiverDoesNotSendToTheKeyboardOrToAnUnapprovedVendor()
    {
        var device = HidReplay.At(0x3434, 0xd028);
        Assert.Null(HidCatalog.Match(device with { Name = "Keychron J8 Ultra 8K" }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [device.Interfaces![0]] }));
        var read = HidCatalog.Request(HidCatalog.Match(device)!, StatusQuery.Battery);
        Assert.NotNull(read.FollowUp);
        var response = new byte[64];
        response[0] = 0xb6;
        response[1] = 3;
        response[3] = response[4] = 0x99;
        response[5] = 0x64;
        response[6] = 0xd0;
        response[7] = 1;
        Assert.Throws<DeviceException>(() => read.FollowUp(response));
        response[3] = response[4] = 0x34;
        Assert.Equal(0xb3, read.FollowUp(response).Payload[0]);
        foreach (byte model in new byte[] { 0x49, 0x50, 0x56, 0x9d })
        {
            response[5] = model;
            Assert.Equal(0xb3, read.FollowUp(response).Payload[0]);
        }
        response[5] = 0x4a;
        Assert.Throws<DeviceException>(() => read.FollowUp(response));
        response[5] = 0x49;
        response[0] = 0xb4;
        Assert.Throws<DeviceException>(() => read.FollowUp(response));
        Assert.Throws<DeviceException>(() => read.FollowUp(response.AsMemory(0, 20)));
    }
}
