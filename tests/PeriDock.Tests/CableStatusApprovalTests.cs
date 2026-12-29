using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic descriptors and replies. Neither a device handle nor a user setting is involved.
public sealed class CableStatusApprovalTests
{
    [Fact]
    public async Task Retro87OnlyTheWiredKeyboardWithExclusiveDirectionalIdsCanStartAutomatically()
    {
        var source = HidReplay.At(0x2dc8, 0x2028);
        var control = source.Interfaces![0] with { DedicatedReport = null, DirectionalReports = new(0x81, 2) };
        var input = source.Interfaces[1];
        Endpoint From(params HidInterface[] ports) => HidCatalog.Classify(source with { Interfaces = ports });
        var cable = From(control, input);
        Assert.True(cable.AutoReadCandidate);
        Assert.True(HidCatalog.NeedsReportMetadata(0x2dc8, 0x2028));
        var request = HidCatalog.Request(HidCatalog.Match(cable)!, StatusQuery.Battery);
        Assert.Null(request.FollowUp);
        Assert.Equal(new byte[] { 0x81, 4, 10 }, request.Payload[..3]);
        Assert.False(request.Payload.AsSpan(3).ContainsAnyExcept((byte)0));
        Assert.False(From(control).AutoReadCandidate);
        Assert.False(From(control, input, input with { HandleKey = "pad", Usage = 5 }).AutoReadCandidate);
        Assert.False(From(control, input, control with { HandleKey = "clone" }).AutoReadCandidate);
        Assert.False(From(control with { DedicatedReport = 2 }, input).AutoReadCandidate);
        foreach (var pair in new HidReportIds?[] { null, new(2, 0x81), new(0x81, 3), new(0x80, 2), new(2, 2) })
            Assert.False(From(control with { DirectionalReports = pair }, input).AutoReadCandidate);

        var radio = HidReplay.At(0x2dc8, 0x202e);
        Assert.False(HidCatalog.Classify(radio with { Interfaces =
            [radio.Interfaces![0] with { DirectionalReports = new(0x81, 2) }, radio.Interfaces[1]] }).AutoReadCandidate);
        byte[] reply = [2, 4, 3, 10, 6, 0, 0, 0, 0, 0, 68, .. new byte[53]];
        var replay = new HidReplay(reply);
        Assert.Equal(68, Assert.Single((await replay.ReadAsync(cable)).Cells).Percent);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        Assert.False(replay.Claimed);
        reply[0] = 0x81;
        Assert.Empty((await new HidReplay(reply).ReadAsync(cable)).Cells);
    }

    [Fact]
    public async Task A7RequiresBothCollectionAndReportEvenWithOverlappingVendorUsages()
    {
        var device = HidReplay.At(0x3837, 0x4031);
        var power = device.Interfaces![0] with { CollectionNumber = 2, DedicatedReport = 0x4d };
        var sibling = power with { HandleKey = "other", CollectionNumber = 1, DedicatedReport = null };
        var lighting = power with { HandleKey = "lighting", Interface = 3, CollectionNumber = null };
        Endpoint From(params HidInterface[] ports) => HidCatalog.Classify(device with { Interfaces = ports });
        var wired = From(sibling, power, lighting);
        Assert.True(wired.AutoReadCandidate);
        Assert.True(From(lighting, power, sibling).AutoReadCandidate);
        Assert.Same(power, HidCatalog.Match(wired)!.Collection);
        Assert.False(From(sibling, lighting).AutoReadCandidate);
        foreach (var ordinal in new byte?[] { null, 0, 1, 3 })
            Assert.False(From(power with { CollectionNumber = ordinal }).AutoReadCandidate);
        Assert.False(From(power with { DedicatedReport = null }).AutoReadCandidate);
        Assert.False(From(power with { Interface = 3 }).AutoReadCandidate);
        Assert.False(From(power, power with { HandleKey = "other" }).AutoReadCandidate);
        Assert.False(From(power, sibling with { HandleKey = power.HandleKey }).AutoReadCandidate);
        Assert.False(From(power, sibling, sibling with { HandleKey = "clone" }).AutoReadCandidate);
        Assert.False(From(power, sibling with { CollectionNumber = 3, DedicatedReport = 0x45 }).AutoReadCandidate);

        var request = HidCatalog.Request(HidCatalog.Match(wired)!, StatusQuery.Battery);
        Assert.Equal(new StatusReportPair(0x4d, 0x4d), HidCatalog.Match(wired)!.Reports);
        Assert.Equal((byte)0x4d, request.ExpectedReport);
        Assert.Null(request.FollowUp);
        var data = new byte[64];
        data[0] = 0x4d;
        data[1] = data[2] = 1;
        data[3] = 16;
        data[5] = 9;
        data[8] = 0x37;
        data[9] = 0x38;
        data[10] = 0x26;
        data[11] = 0x40;
        data[18] = data[19] = 1;
        data[20] = 83;
        for (int i = 2; i < 24; i++) data[24] ^= data[i];
        var replay = new HidReplay(data);
        var cell = Assert.Single((await replay.ReadAsync(wired)).Cells);
        Assert.Equal(83, cell.Percent);
        Assert.Equal(ChargeState.Charging, cell.Charge);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        Assert.False(replay.Claimed);
        data[10] ^= 1;
        Assert.Equal(Failure.InvalidReport, (await new HidReplay(data).ReadAsync(wired)).Error);
        data[24] ^= 1;
        Assert.Equal(Failure.Unsupported, (await new HidReplay(data).ReadAsync(wired)).Error);
    }

    [Fact]
    public void SharedKeyboardWithKnownWakeRiskIsNotAutomaticallyPolled()
    {
        var keyboard = HidReplay.At(0x3554, 0xfa09);
        Assert.True(keyboard.PollSensitive);
        Assert.False(keyboard.AutoReadCandidate);
    }
}
