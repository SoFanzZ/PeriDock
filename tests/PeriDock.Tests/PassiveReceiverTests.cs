using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Offline transcripts. The only outgoing operation these receivers can build
// is an empty Listen request, even when a user manually enables the rule.
public sealed class PassiveReceiverTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);

    private static byte[] Frame(string prefix)
    {
        byte[] frame = new byte[64];
        Convert.FromHexString(prefix).CopyTo(frame, 0);
        return frame;
    }

    [Theory]
    [InlineData(0x3837, 0x600d, "MCHOSE V9 Turbo", "55653202", 50, ChargeState.Discharging, 600)]
    [InlineData(0x3837, 0x600a, "MCHOSE V9 Turbo+", "55653B03", 59, ChargeState.Charging, 600)]
    [InlineData(0x3837, 0x600a, "MCHOSE V9 Turbo+", "55656404", 100, ChargeState.Full, 600)]
    [InlineData(0x3837, 0x600d, "MCHOSE V9 Turbo", "55650102", 1, ChargeState.Discharging, 600)]
    [InlineData(0x7768, 0x6426, "AJAZZ NearLink", "06FA030000033200", 50, ChargeState.Unknown, 75)]
    [InlineData(0x7768, 0x6426, "AJAZZ AJ159 NearLink", "06FA030000036401", 100, ChargeState.Unknown, 75)]
    public async Task OnlyStatusInputOnThePrimaryCollection(ushort vid, ushort pid, string name, string data,
        int percent, ChargeState charge, int quietSeconds)
    {
        var endpoint = HidReplay.At(vid, pid, name);
        Assert.True(endpoint.AutoReadCandidate);
        Assert.True(endpoint.ListenOnly);
        Assert.Equal(BatteryMethod.PassiveReport, endpoint.Method);
        Assert.Equal(vid == 0x7768 ? LinkKind.NearLink : LinkKind.Receiver, endpoint.Link);
        var target = HidCatalog.Match(endpoint)!;
        Assert.True(HidCatalog.IsListenOnly(target));
        Assert.Equal(vid == 0x7768 ? 0xffb2 : 0xff90, target.Collection.Page);
        Assert.Equal(TimeSpan.FromSeconds(quietSeconds), PassiveStatus.QuietInterval(target));
        var listen = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Equal(HidExchange.Listen, listen.Exchange);
        Assert.Empty(listen.Payload);
        Assert.Null(listen.FollowUp);
        Assert.Equal(64, listen.ReplyLength);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        var frame = Frame(data);
        Assert.True(listen.IsReply(frame));
        Assert.False(listen.IsReply(frame.AsMemory(0, 63)));
        Assert.Empty(PassiveStatus.Decode(target, frame.AsMemory(0, 63), Now).Cells);
        var cell = Assert.Single(PassiveStatus.Decode(target, frame, Now).Cells);
        Assert.Equal(percent, cell.Percent);
        Assert.Equal(charge, cell.Charge);
        Assert.Equal(Origin.PassiveHid, cell.Source);
        Assert.Equal(Now, cell.SampledAt);
        var io = new HidReplay(frame);
        Assert.Equal(cell.Percent, Assert.Single((await io.ReadAsync(endpoint)).Cells).Percent);
        Assert.Equal(StatusQuery.Battery, Assert.Single(io.Queries));
        Assert.False(io.Claimed);
    }

    [Theory]
    [InlineData(0x3837, 0x600d, "55650100")]
    [InlineData(0x3837, 0x600d, "55652800")]
    [InlineData(0x3837, 0x600d, "55653C01")]
    [InlineData(0x3837, 0x600d, "55656502")]
    [InlineData(0x3837, 0x600a, "55220204")]
    [InlineData(0x3837, 0x600a, "55AA0100030004220140")]
    [InlineData(0x7768, 0x6426, "0605010000003200")]
    [InlineData(0x7768, 0x6426, "06FA020000010100")]
    [InlineData(0x7768, 0x6426, "06FA030100033200")]
    [InlineData(0x7768, 0x6426, "06FA030000023200")]
    [InlineData(0x7768, 0x6426, "06FA030000033202")]
    [InlineData(0x7768, 0x6426, "06FA030000036500")]
    public void IgnoreCommandsEchoesAndOtherStatusTypes(ushort vid, ushort pid, string data)
    {
        var target = HidCatalog.Match(HidReplay.At(vid, pid))!;
        var frame = Frame(data);
        Assert.False(HidCatalog.Request(target, StatusQuery.Battery).IsReply(frame));
        Assert.Equal(Failure.InvalidReport, PassiveStatus.Decode(target, frame, Now).Error);
    }

    [Theory]
    [InlineData(0x3837, 0x600a, "5565641A", Failure.Disconnected)]
    [InlineData(0x3837, 0x600d, "5565001A", Failure.Disconnected)]
    [InlineData(0x3837, 0x600d, "55650002", Failure.Pending)]
    [InlineData(0x7768, 0x6426, "06FA030000030000", Failure.Pending)]
    public void ALinkBreakOrPlaceholderClearsTheLevel(ushort vid, ushort pid, string data, Failure expected)
    {
        var target = HidCatalog.Match(HidReplay.At(vid, pid))!;
        var frame = Frame(data);
        Assert.True(HidCatalog.Request(target, StatusQuery.Battery).IsReply(frame));
        var reading = PassiveStatus.Decode(target, frame, Now);
        Assert.Empty(reading.Cells);
        Assert.Equal(expected, reading.Error);
    }

    [Theory]
    [InlineData(0x3837, 0x600a, "MCHOSE V9 Turbo")]
    [InlineData(0x3837, 0x600d, "MCHOSE V9 Turbo+")]
    [InlineData(0x7768, 0x6426, "AJAZZ AJ179 NearLink")]
    [InlineData(0x291d, 0x385d, "MCHOSE S9 PRO")]
    public void AnotherNameMissingSiblingOrConflictingInterfaceFailsClosed(ushort vid, ushort pid, string other)
    {
        var device = HidReplay.At(vid, pid);
        var first = device.Interfaces![0];
        var second = device.Interfaces[1];
        Assert.Null(HidCatalog.Match(device with { Name = other }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [first] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [first, second with { HandleKey = first.HandleKey }] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [first with { Interface = 3 }, second] }));
        Assert.Null(HidCatalog.Match(device with { Interfaces = [first, second, first with { HandleKey = "extra" }] }));
    }
}
