using PeriDock.Adapters.Hid;
using PeriDock.Core;

namespace PeriDock.Tests;

// Synthetic USB layouts and response transcripts only.
public sealed class DriverCoreFamilyTests
{
    private static byte[] Packet(string hex)
    {
        var data = new byte[65];
        Convert.FromHexString(hex).CopyTo(data, 0);
        return data;
    }

    private static Endpoint Fixture(ushort vid, ushort pid) =>
        CatalogTests.ApprovedFixture(DriverCore.Profiles.Single(p => p.Vid == vid && p.Pid == pid));

    [Fact]
    public async Task EveryNewIdentityUsesOneStatusTransactionAndOnlyItsOwnDecoder()
    {
        var rows = DriverCore.Profiles.Where(p => p.FamilyMatch).ToArray();
        Assert.Equal(176, rows.Select(p => (p.Vid, p.Pid)).Distinct().Count());
        Assert.Equal(81, rows.Count(p => p.Link == LinkKind.Cable));
        Assert.Equal(91, rows.Count(p => p.Link == LinkKind.Receiver));
        Assert.Equal(4, rows.Count(p => p.Link == LinkKind.NearLink));
        var modern = Packet("00A100020200830159");
        var legacy = Packet("00A1028F010159");
        int legacyCount = 0;
        foreach (var profile in rows)
        {
            var device = HidCatalog.Classify(CatalogTests.ApprovedFixture(profile)) with { AutomaticRead = true };
            Assert.True(device.AutoReadCandidate, $"{profile.Vid:X4}:{profile.Pid:X4}");
            Assert.Equal(profile.Link, device.Link);
            if (device.Link is LinkKind.Receiver or LinkKind.NearLink)
            {
                Assert.Throws<DeviceException>(() => DriverCore.Request(HidCatalog.Match(device)!));
                device = device with { RespondingToInput = true };
            }
            var target = HidCatalog.Match(device)!;
            var request = HidCatalog.Request(target, StatusQuery.Battery);
            bool old = request.Payload[3] == 0x8f;
            if (old) legacyCount++;
            Assert.Equal(HidExchange.Feature, request.Exchange);
            Assert.Equal(200, request.FeatureReadIntervalMs);
            Assert.Null(request.FollowUp);
            Assert.False(request.IsReply(request.Payload));
            Assert.False(request.IsReply(old ? modern : legacy));
            var reply = old ? legacy : modern;
            Assert.True(request.IsReply(reply));
            var replay = new HidReplay(reply);
            var cell = Assert.Single((await replay.ReadAsync(device)).Cells);
            Assert.Equal(89, cell.Percent);
            Assert.Equal(ChargeState.Charging, cell.Charge);
            Assert.Equal([StatusQuery.Battery], replay.Queries);
            Assert.False(replay.Claimed);
        }
        Assert.Equal(40, legacyCount);
    }

    [Theory]
    [InlineData(0x373e, 0x0054, LinkKind.Cable, "00000000020083")]
    [InlineData(0x37b0, 0x0054, LinkKind.Receiver, "00000002020083")]
    [InlineData(0x373e, 0x0032, LinkKind.Cable, "00000000020083")]
    [InlineData(0x37b0, 0x0032, LinkKind.Receiver, "00000002020083")]
    [InlineData(0x373e, 0x006a, LinkKind.Cable, "00000000020083")]
    [InlineData(0x37b0, 0x0050, LinkKind.Cable, "00000002020083")]
    [InlineData(0x37b0, 0x0052, LinkKind.Cable, "00000002020083")]
    [InlineData(0x33e4, 0x3608, LinkKind.Cable, "00000002020083")]
    [InlineData(0x33e4, 0x5807, LinkKind.Receiver, "0000028F01")]
    [InlineData(0x33e4, 0x5808, LinkKind.Cable, "0000028F00")]
    [InlineData(0x3973, 0x0210, LinkKind.NearLink, "00000002020083")]
    public void AddressIsScopedToTheVendorProductPair(ushort vid, ushort pid, LinkKind link, string expected)
    {
        var target = HidCatalog.Match(Fixture(vid, pid))!;
        Assert.Equal(link, target.Link);
        Assert.Equal(Packet(expected), DriverCore.Request(target).Payload);
        Assert.Throws<DeviceException>(() => DriverCore.Request(target with { Link = LinkKind.Usb }));
    }

    [Theory]
    [InlineData(0x0210)]
    [InlineData(0x0211)]
    [InlineData(0x0214)]
    [InlineData(0x0215)]
    public void NearLinkFeatureChannelCannotFallBackToTheProMaxTransport(ushort pid)
    {
        var raw = Fixture(0x3973, pid);
        var target = HidCatalog.Match(raw)!;
        var port = target.Collection;
        Assert.Equal(LinkKind.NearLink, target.Link);
        Assert.True(port is { Page: 0xffa0, Usage: 2, InputLength: 0, OutputLength: 0, FeatureLength: 65 });
        Assert.Equal(AutomaticReadTrigger.Activity, HidCatalog.Classify(raw).AutomaticTrigger);
        var request = DriverCore.Request(target);
        Assert.Equal(new FeatureReportLayout(0, 65), request.FeatureLayout);
        Assert.False(request.IsReply(Packet("01A100020200830057")));
        foreach (var other in new[] { port with { Pid = 0x0212 }, port with { Pid = 0x0213 },
                     port with { InputLength = 64, OutputLength = 64 }, port with { Page = 0xffff, Usage = 0 },
                     port with { DedicatedReport = 1 }, port with { Usage = 1 } })
            Assert.Throws<DeviceException>(() => DriverCore.Request(target with { Collection = other }));
    }

    [Theory]
    [InlineData("0002028F010036", Failure.Disconnected)]
    [InlineData("00A0028F010036", Failure.Disconnected)]
    [InlineData("00A3028F010036", Failure.Busy)]
    [InlineData("00A1028F010000", Failure.Pending)]
    [InlineData("00A1028F01FF36", Failure.InvalidReport)]
    [InlineData("00A1028F010065", Failure.InvalidReport)]
    [InlineData("00A1028E010036", Failure.InvalidReport)]
    [InlineData("00A1038F010036", Failure.InvalidReport)]
    [InlineData("00A100020200830036", Failure.InvalidReport)]
    public void InvalidOrOfflineLegacyRepliesCannotPublishOldSamples(string hex, Failure expected)
    {
        var target = HidCatalog.Match(Fixture(0x33e4, 0x5317))!;
        var frame = Packet(hex);
        var result = DriverCore.Decode(target, frame, DateTimeOffset.UnixEpoch);
        Assert.Equal(expected, result.Error);
        Assert.Empty(result.Cells);
        Assert.False(DriverCore.Request(target).IsReply(frame.AsMemory(0, 64)));
    }

    [Theory]
    [InlineData(0x33e4, 0x3617)]
    [InlineData(0x3770, 0x0300)]
    [InlineData(0x36a7, 0xa883)]
    public void AlternateStatusRequiresTheRightFirmwareFamilyAndExactCommandEcho(ushort vid, ushort pid)
    {
        var frame = Packet("00A200020200830057");
        var target = HidCatalog.Match(Fixture(vid, pid))!;
        Assert.Equal(87, Assert.Single(DriverCore.Decode(target, frame, DateTimeOffset.UnixEpoch).Cells).Percent);
        Assert.False(DriverCore.Request(HidCatalog.Match(Fixture(0x37b0, 0x0001))!).IsReply(frame));
        Assert.False(DriverCore.Request(HidCatalog.Match(Fixture(0x33e4, 0x5807))!).IsReply(frame));
        Assert.False(DriverCore.Request(target).IsReply(Packet("00A1028F0200830057")));
        frame[5] = 1;
        Assert.False(DriverCore.Request(target).IsReply(frame));
    }

    [Fact]
    public void A5MayOmitTheResultLengthWithoutRelaxingTheAx5Decoder()
    {
        var frame = Packet("00A100000000830140");
        var target = HidCatalog.Match(Fixture(0x2023, 0xf013))!;
        Assert.Equal(64, Assert.Single(DriverCore.Decode(target, frame, DateTimeOffset.UnixEpoch).Cells).Percent);
        Assert.False(DriverCore.Request(HidCatalog.Match(Fixture(0x2023, 0xf024))!).IsReply(frame));
        frame[5] = 1;
        Assert.False(DriverCore.Request(target).IsReply(frame));
    }

    [Fact]
    public void NonMatchingTransportsAndExistingAuroraRoutesStayOutOfThisCatalogue()
    {
        foreach (var pair in new[] { (0x3770, 0x1136), (0x3770, 0x1300), (0x36a7, 0xa887), (0x36a7, 0xa888),
                     (0x33e4, 0x3854), (0x33e4, 0x4219), (0x37b0, 0x0015), (0x373e, 0x001c),
                     (0x373e, 0x001e), (0x36a7, 0xa871), (0x36a7, 0xa882), (0x373e, 0xb084) })
            Assert.DoesNotContain(DriverCore.Profiles, p => (p.Vid, p.Pid) == pair);
    }

    [Fact]
    public void LessSpecificNamesNeedTheRightFeatureAndOnlyOnePointer()
    {
        var raw = Fixture(0x3770, 0x0300) with { Name = "Hyperlight 8K Wireless Dongle" };
        var port = raw.Interfaces![0] with { Interface = 3 };
        var pointer = raw.Interfaces[1];
        Assert.True(HidCatalog.Classify(raw with { Interfaces = [port, pointer] }).AutoReadCandidate);
        foreach (var name in new[] { "Hyperlight DFU", "Hyperlight Bootloader", "Hyperlight Firmware Updater" })
            Assert.False(HidCatalog.Classify(raw with { Name = name }).AutoReadCandidate);
        foreach (var other in new[] { port with { Interface = -1 }, port with { FeatureLength = 64 },
            port with { InputLength = 1 }, port with { Page = 0xff01 } })
            Assert.False(HidCatalog.Classify(raw with { Interfaces = [other, pointer] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [port] }).AutoReadCandidate);
        Assert.False(HidCatalog.Classify(raw with { Interfaces = [port, pointer, pointer with { HandleKey = "b" }] }).AutoReadCandidate);
    }
}
