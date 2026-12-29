using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic descriptor and protocol regressions. No hardware or settings are accessed.
public sealed class WiredMouseReadTests
{
    private static HidProfile Profile(ushort vid, ushort pid) =>
        HidCatalog.Profiles.Single(p => p.Vid == vid && p.Pid == pid);

    private static Endpoint Automatic(ushort vid, ushort pid)
    {
        var device = HidCatalog.Classify(CatalogTests.ApprovedFixture(Profile(vid, pid)));
        Assert.True(device.AutoReadCandidate);
        Assert.Equal(LinkKind.Cable, device.Link);
        return device with { AutomaticRead = true };
    }

    private static StatusRequest SingleRequest(Endpoint device)
    {
        var target = HidCatalog.Match(device)!;
        Assert.True(target.AutoReadCandidate);
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.ReceiverLink));
        Assert.Throws<DeviceException>(() => HidCatalog.Request(target, StatusQuery.Charging));
        var request = HidCatalog.Request(target, StatusQuery.Battery);
        Assert.Null(request.FollowUp);
        Assert.False(request.IsReply(request.Payload));
        return request;
    }

    [Theory]
    [InlineData(0x093a, 0xe010)]
    [InlineData(0x093a, 0xe020)]
    [InlineData(0x093a, 0xea01)]
    [InlineData(0x36a7, 0xa871)]
    [InlineData(0x373e, 0x001c)]
    [InlineData(0x373b, 0x108b)]
    [InlineData(0x03f0, 0x048e)]
    [InlineData(0x03f0, 0x0d97)]
    [InlineData(0x391d, 0x1026)]
    public async Task ReviewedCableIsBoundToTheExactProfileAndCannotSurviveAHotSwap(ushort vid, ushort pid)
    {
        var profile = Profile(vid, pid);
        foreach (var mutated in new[] {
            profile with { Link = LinkKind.Receiver }, profile with { Pid = 1 },
            profile with { Source = "unknown" }, profile with { Revision = 1 },
            profile with { Products = [.. profile.Products, "unreviewed"] },
            profile with { Kind = DeviceKind.Keyboard }, profile with { Slots = 1 },
            profile with { Reports = new(9, 9) }, profile with { Companion = profile.Channel },
            profile with { Channel = profile.Channel with { Usage = 9 } }
        }) Assert.False(mutated.AutoReadCandidate);
        var automatic = Automatic(vid, pid);
        var port = Assert.Single(automatic.Interfaces!);
        foreach (var changed in new[] {
            automatic with { Name = "Unknown" },
            automatic with { UsbMatch = UsbMatch.Ambiguous, UsbProperty = UsbBatteryProperty.Conflicting },
            automatic with { Key = automatic.Key with { Slot = 1 } },
            automatic with { Interfaces = [port, port with { HandleKey = "duplicate" }] },
            automatic with { Interfaces = [port with { InputLength = 1 }] }
        })
        {
            var replay = new HidReplay();
            Assert.Equal(Failure.Unsupported, (await replay.ReadAsync(changed)).Error);
            Assert.Empty(replay.Queries);
            Assert.False(replay.Claimed);
        }
    }

    [Theory]
    [InlineData(0xe010)]
    [InlineData(0xe020)]
    [InlineData(0xea01)]
    public async Task NinjaPowerUsesOnlyTheSixteenByteLevelMailbox(ushort pid)
    {
        var cable = Automatic(0x093a, pid);
        var status = Assert.Single(cable.Interfaces!);
        var control = status with { HandleKey = "other", FeatureLength = 64 };
        cable = cable with { Interfaces = [control, status] };
        var request = SingleRequest(cable);
        Assert.Equal(HidExchange.Feature, request.Exchange);
        Assert.Equal(new FeatureReportLayout(6, 16), request.FeatureLayout);
        Assert.Equal(Convert.FromHexString("06120000010000000000000000000000"), request.Payload);
        var data = request.Payload.ToArray();
        data[6] = 1;
        data[8] = 53;
        var replay = new HidReplay(data);
        var cell = Assert.Single((await replay.ReadAsync(cable)).Cells);
        Assert.Equal(53, cell.Percent);
        Assert.Equal(ChargeState.Unknown, cell.Charge);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        Assert.False(replay.Claimed);
        await using var adapter = new HidBatteryAdapter(replay, TimeProvider.System);
        Assert.Equal(Capability.Percent, adapter.Capabilities(cable));
        Assert.True(adapter.Capabilities(cable with { AutomaticRead = false }).HasFlag(Capability.Charging));
        foreach (byte invalid in new byte[] { 0, 101, 255 })
        {
            data[8] = invalid;
            var bus = new HidReplay(data);
            Assert.Empty((await bus.ReadAsync(cable)).Cells);
            Assert.Equal([StatusQuery.Battery], bus.Queries);
        }
        Assert.False(HidCatalog.Classify(cable with { Interfaces = [control] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(cable with { Interfaces = [control with { FeatureLength = 63 }, status] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(cable with { Interfaces = [control with { HandleKey = status.HandleKey }, status] }).AutoReadCandidate);
    }

    [Fact]
    public void ASharedNameCannotAuthorizeTheOtherNinjutsoVariants()
    {
        foreach (ushort pid in new ushort[] { 0xae12, 0xae13, 0xae14, 0xae15, 0xae16, 0xae8a, 0xae8c })
            Assert.False(HidReplay.At(0x1915, pid).AutoReadCandidate);
        foreach (ushort pid in new ushort[] { 0xeb01, 0xeb02 })
            Assert.False(HidReplay.At(0x093a, pid).AutoReadCandidate);
    }

    [Theory]
    [InlineData(0x36a7, 0xa871, true)]
    [InlineData(0x373e, 0x001c, false)]
    public async Task UnnumberedFeatureRequiresTheExactMailboxAndModelStatus(ushort vid, ushort pid, bool beast)
    {
        var cable = Automatic(vid, pid);
        var request = SingleRequest(cable);
        Assert.Equal(HidExchange.Feature, request.Exchange);
        Assert.Equal(new FeatureReportLayout(0, 65), request.FeatureLayout);
        Assert.Equal(65, request.Payload.Length);
        Assert.Equal(Convert.FromHexString("00000002020083"), request.Payload[..7]);
        Assert.False(request.Payload.AsSpan(7).ContainsAnyExcept((byte)0));
        var frame = request.Payload.ToArray();
        frame[1] = 0xa1;
        frame[7] = 1;
        frame[8] = 68;
        var io = new HidReplay(frame);
        var sample = Assert.Single((await io.ReadAsync(cable)).Cells);
        Assert.Equal(68, sample.Percent);
        Assert.Equal(ChargeState.Charging, sample.Charge);
        Assert.Equal([StatusQuery.Battery], io.Queries);
        frame[1] = 0xa2;
        Assert.Equal(beast, request.IsReply(frame));
        Assert.Equal(beast, (await new HidReplay(frame).ReadAsync(cable)).Cells.Any());
        frame[6] = 0x81;
        Assert.False(request.IsReply(frame));
        Assert.False(HidCatalog.Classify(cable with { Name = "LAMZU MAYA X 8K DONGLE" }).AutoReadCandidate);
    }

    [Theory]
    [InlineData(0x03f0, 0x048e, "0051", "00510000094201", 66)]
    [InlineData(0x03f0, 0x0d97, "5002", "51022C01", 44)]
    [InlineData(0x391d, 0x1026, "B306", "B40600202060900120034006800C001901060005A450C3", 36)]
    public async Task WiredStatusNeverUsesSlotsLinkProbesOrAnAlternateReport(ushort vid, ushort pid,
        string command, string response, int percent)
    {
        var cable = Automatic(vid, pid);
        var port = Assert.Single(cable.Interfaces!);
        var request = SingleRequest(cable);
        Assert.Equal(HidExchange.Output, request.Exchange);
        Assert.Equal(Convert.FromHexString(command), request.Payload[..2]);
        Assert.False(request.Payload.AsSpan(2).ContainsAnyExcept((byte)0));
        var frame = new byte[request.ReplyLength];
        Convert.FromHexString(response).CopyTo(frame, 0);
        Assert.True(request.IsReply(frame));
        var replay = new HidReplay(frame);
        var sample = Assert.Single((await replay.ReadAsync(cable)).Cells);
        Assert.Equal(percent, sample.Percent);
        Assert.Equal(ChargeState.Charging, sample.Charge);
        Assert.Equal([StatusQuery.Battery], replay.Queries);
        foreach (var changed in new[] {
            port with { DirectionalReports = null, DedicatedReport = null },
            port with { DirectionalReports = new(0xb5, 0xb4) },
            port with { DedicatedReport = 9 }
        }) Assert.False(HidCatalog.Classify(cable with { Interfaces = [changed] }).AutoReadCandidate);
    }

    [Fact]
    public void Kc2RejectsAReceiverCompanionEvenWithTheCableProductId()
    {
        var cable = Automatic(0x391d, 0x1026);
        var port = Assert.Single(cable.Interfaces!);
        var radio = new HidInterface("rf", port.Vid, port.Pid, port.Revision, 2, 0x008c, 1, 33, 33, 0);
        Assert.False(HidCatalog.Classify(cable with { Interfaces = [radio, port] }).AutoReadCandidate);
        Assert.False(HidReplay.At(0x391d, 0x1a23).AutoReadCandidate);
    }

    [Fact]
    public async Task Haste2DoesNotReportAnEmptyHeaderAsAFlatBattery()
    {
        var cable = Automatic(0x03f0, 0x0d97);
        var frame = new byte[64];
        frame[0] = 0x51;
        frame[1] = 2;
        frame[^1] = 1;
        var io = new HidReplay(frame);
        Assert.Equal(Failure.Pending, (await io.ReadAsync(cable)).Error);
        Assert.Equal([StatusQuery.Battery], io.Queries);
        frame[3] = 1;
        var sample = Assert.Single((await new HidReplay(frame).ReadAsync(cable)).Cells);
        Assert.Equal(0, sample.Percent);
        Assert.Equal(ChargeState.Charging, sample.Charge);
    }

    [Fact]
    public void EvisionRequiresTheFullNameAndRejectsThePairingAndRadioReports()
    {
        var cable = Automatic(0x373b, 0x108b);
        var request = SingleRequest(cable);
        Assert.Equal(4, request.Payload[0]);
        Assert.Equal(0x1a, request.Payload[3]);
        Assert.False(request.Payload.AsSpan(4).ContainsAnyExcept((byte)0));
        var echoed = request.Payload.ToArray();
        echoed[^1] = 1;
        Assert.False(request.IsReply(echoed));
        Assert.Empty(Evision.Decode(echoed, LinkKind.Cable, DateTimeOffset.UnixEpoch).Cells);
        var port = Assert.Single(cable.Interfaces!);
        Assert.True(HidCatalog.Classify(cable with { Name = "X1 Ultimate" }).AutoReadCandidate);
        foreach (var alias in new[] { "ATK X1", "X1" })
            Assert.False(HidCatalog.Classify(cable with { Name = alias }).AutoReadCandidate);
        foreach (var changed in new[] {
            port with { DedicatedReport = 9 }, port with { DedicatedReport = 5 },
            port with { FeatureLength = 64 }, port with { Interface = -1 }
        }) Assert.False(HidCatalog.Classify(cable with { Interfaces = [changed] }).AutoReadCandidate);
    }
}
